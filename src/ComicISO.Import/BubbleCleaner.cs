using ComicISO.Format.Models;
using ComicISO.Rendering;
using SkiaSharp;

namespace ComicISO.Import;

/// <summary>
/// Abstraction for erasing/inpainting original comic dialogue inside a region.
/// Allows plugging in local AI ONNX models (e.g., LaMa) alongside fast built-in cleaners.
/// </summary>
public interface IInpaintingProvider
{
    byte[] CleanRegion(byte[] pageImageBytes, RegionShape shape, SKColor? overrideColor = null);
}

/// <summary>
/// Border-safe comic bubble cleaner.
/// Samples the dominant background color inside the bubble and erases interior lettering
/// while strictly protecting any dark ink border pixels connected to the outer contour,
/// so the artist's black bubble outline is NEVER eroded.
/// </summary>
public sealed class SmartFillBubbleCleaner : IInpaintingProvider
{
    public byte[] CleanRegion(byte[] pageImageBytes, RegionShape shape, SKColor? overrideColor = null)
    {
        using var data = SKData.CreateCopy(pageImageBytes);
        using var decoded = SKBitmap.Decode(data)
            ?? throw new InvalidDataException("Could not decode comic page image.");

        var bounds = ShapeGeometry.GetBounds(shape);
        if (bounds.IsEmpty)
            return pageImageBytes;

        var fillColor = overrideColor ?? SampleDominantBackgroundColor(decoded, shape);
        var bgLum = Luminance(fillColor);

        // Work on a local crop around the shape so pixel-level outline protection is blazing fast
        var x0 = Math.Max(0, (int)MathF.Floor(bounds.Left) - 2);
        var y0 = Math.Max(0, (int)MathF.Floor(bounds.Top) - 2);
        var x1 = Math.Min(decoded.Width - 1, (int)MathF.Ceiling(bounds.Right) + 2);
        var y1 = Math.Min(decoded.Height - 1, (int)MathF.Ceiling(bounds.Bottom) + 2);
        var cropW = x1 - x0 + 1;
        var cropH = y1 - y0 + 1;
        if (cropW <= 2 || cropH <= 2)
            return pageImageBytes;

        // Rasterize the shape mask on the local crop
        var insideMask = RasterizeShapeMask(shape, x0, y0, cropW, cropH);

        // Protect any dark border pixels connected to the outside of the shape (the comic's black bubble outline!)
        var protectedMask = BuildProtectedBorderMask(decoded, insideMask, x0, y0, cropW, cropH, bgLum);

        // Copy full image to mutable RGBA bitmap and replace only unprotected interior pixels
        using var mutable = decoded.Copy(SKColorType.Rgba8888);
        if (mutable is null)
            return pageImageBytes;

        for (var ly = 0; ly < cropH; ly++)
        {
            var py = y0 + ly;
            var row = ly * cropW;
            for (var lx = 0; lx < cropW; lx++)
            {
                var idx = row + lx;
                if (insideMask[idx] && !protectedMask[idx])
                    mutable.SetPixel(x0 + lx, py, fillColor);
            }
        }

        using var snapshot = SKImage.FromBitmap(mutable);
        using var encoded = snapshot.Encode(SKEncodedImageFormat.Webp, 92);
        return encoded.ToArray();
    }

    private static bool[] RasterizeShapeMask(RegionShape shape, int x0, int y0, int cropW, int cropH)
    {
        using var surface = SKSurface.Create(new SKImageInfo(cropW, cropH, SKColorType.Rgba8888, SKAlphaType.Opaque));
        var canvas = surface.Canvas;
        canvas.Clear(SKColors.Black);
        canvas.Translate(-x0, -y0);

        using var path = ShapeGeometry.CreatePath(shape);
        using var white = new SKPaint { Color = SKColors.White, Style = SKPaintStyle.Fill, IsAntialias = false };
        canvas.DrawPath(path, white);

        using var snap = surface.Snapshot();
        using var bmp = SKBitmap.FromImage(snap);
        var pixels = bmp.Pixels;
        var mask = new bool[cropW * cropH];
        for (var i = 0; i < mask.Length; i++)
            mask[i] = pixels[i].Red > 127;
        return mask;
    }

    /// <summary>
    /// Marks every dark/colored outline pixel touching the exterior of the shape (plus a 1px safety halo)
    /// as protected via flood-fill along dark border strokes. Isolated interior letters are NOT connected
    /// to the exterior border and are cleanly erased.
    /// </summary>
    private static bool[] BuildProtectedBorderMask(
        SKBitmap decoded,
        bool[] insideMask,
        int x0,
        int y0,
        int cropW,
        int cropH,
        double bgLum)
    {
        var protectedMask = new bool[cropW * cropH];
        var darkThreshold = Math.Max(40.0, bgLum - 42.0);
        var isDark = new bool[cropW * cropH];

        for (var ly = 0; ly < cropH; ly++)
        {
            var py = y0 + ly;
            var row = ly * cropW;
            for (var lx = 0; lx < cropW; lx++)
            {
                var px = x0 + lx;
                var lum = Luminance(decoded.GetPixel(px, py));
                isDark[row + lx] = lum < darkThreshold;
            }
        }

        // Seed flood-fill ONLY from dark pixels inside the shape that are DIRECTLY touching
        // a dark pixel strictly OUTSIDE the shape (i.e. a real comic border crossing the contour).
        // Interior letters/descenders grazing the contour edge have white pixels outside, so they are ALWAYS erased!
        var queue = new Queue<int>(256);
        for (var ly = 0; ly < cropH; ly++)
        {
            var row = ly * cropW;
            for (var lx = 0; lx < cropW; lx++)
            {
                var idx = row + lx;
                if (!insideMask[idx] || !isDark[idx])
                    continue;

                var touchesDarkOutside =
                    (lx > 0 && !insideMask[idx - 1] && isDark[idx - 1]) ||
                    (lx < cropW - 1 && !insideMask[idx + 1] && isDark[idx + 1]) ||
                    (ly > 0 && !insideMask[idx - cropW] && isDark[idx - cropW]) ||
                    (ly < cropH - 1 && !insideMask[idx + cropW] && isDark[idx + cropW]);

                if (touchesDarkOutside)
                {
                    protectedMask[idx] = true;
                    queue.Enqueue(idx);
                }
            }
        }

        // Follow dark border ink inward along connected stroke pixels (max depth capped to avoid eating attached art)
        var maxProtected = (int)(cropW * cropH * 0.35);
        var protectedCount = queue.Count;

        while (queue.Count > 0 && protectedCount < maxProtected)
        {
            var idx = queue.Dequeue();
            var cx = idx % cropW;
            var cy = idx / cropW;

            TryProtect(idx - 1, cx > 0);
            TryProtect(idx + 1, cx < cropW - 1);
            TryProtect(idx - cropW, cy > 0);
            TryProtect(idx + cropW, cy < cropH - 1);

            void TryProtect(int nIdx, bool inBounds)
            {
                if (!inBounds || !insideMask[nIdx] || protectedMask[nIdx] || !isDark[nIdx])
                    return;

                protectedMask[nIdx] = true;
                protectedCount++;
                queue.Enqueue(nIdx);
            }
        }

        // Dilate protected border by 1px to preserve smooth anti-aliased edge transitions next to black ink
        var halo = (bool[])protectedMask.Clone();
        for (var ly = 1; ly < cropH - 1; ly++)
        {
            var row = ly * cropW;
            for (var lx = 1; lx < cropW - 1; lx++)
            {
                var idx = row + lx;
                if (!protectedMask[idx])
                    continue;

                halo[idx - 1] = true;
                halo[idx + 1] = true;
                halo[idx - cropW] = true;
                halo[idx + cropW] = true;
            }
        }

        return halo;
    }

    private static SKColor SampleDominantBackgroundColor(SKBitmap bitmap, RegionShape shape)
    {
        var bounds = ShapeGeometry.GetBounds(shape);
        if (bounds.IsEmpty)
            return SKColors.White;

        var samples = new List<SKColor>();
        var steps = 24;
        for (var i = 0; i < steps; i++)
        {
            var t = (i + 0.5f) / steps;
            var y = (int)Math.Clamp(bounds.Top + t * bounds.Height, 0, bitmap.Height - 1);
            var (left, right) = ShapeGeometry.GetHorizontalSpanAtY(shape, y, padding: null);

            var inset = MathF.Min(10f, MathF.Max(2f, (right - left) * 0.12f));
            var lx = (int)Math.Clamp(left + inset, 0, bitmap.Width - 1);
            var rx = (int)Math.Clamp(right - inset, 0, bitmap.Width - 1);

            samples.Add(bitmap.GetPixel(lx, y));
            samples.Add(bitmap.GetPixel(rx, y));
        }

        if (samples.Count == 0)
            return SKColors.White;

        // Sort by luminance and pick the 80th percentile pixel to reject dark lettering & border strokes
        samples.Sort((a, b) => Luminance(a).CompareTo(Luminance(b)));
        return samples[(int)(samples.Count * 0.80)];
    }

    private static double Luminance(SKColor c) => 0.299 * c.Red + 0.587 * c.Green + 0.114 * c.Blue;
}
