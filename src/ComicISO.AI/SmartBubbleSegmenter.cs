using ComicISO.Format.Models;
using SkiaSharp;

namespace ComicISO.AI;

/// <summary>
/// Abstraction for interactive point-prompted bubble segmentation (click inside a bubble
/// to automatically trace its exact contour). Designed so local ONNX models such as
/// MobileSAM can plug in alongside the built-in uniform-region segmenter.
/// </summary>
public interface IPointBubbleSegmenter
{
    DetectedBubble? SegmentAtPoint(byte[] pageImageBytes, Point2D clickPoint);
}

/// <summary>
/// Interactive "Smart Click" comic bubble segmenter.
/// Given a single click inside any speech bubble, rectangular caption, or thought cloud
/// (even if the click lands directly on a black letter), snaps to the bubble's uniform
/// background, floods to the dark outline, fills interior text holes, and extracts the exact contour.
/// </summary>
public sealed class SmartBubbleSegmenter : IPointBubbleSegmenter
{
    private readonly int _colorTolerance;
    private readonly int _maxWorkingDimension;

    public SmartBubbleSegmenter(int colorTolerance = 28, int maxWorkingDimension = 800)
    {
        _colorTolerance = colorTolerance;
        _maxWorkingDimension = maxWorkingDimension;
    }

    public DetectedBubble? SegmentAtPoint(byte[] pageImageBytes, Point2D clickPoint)
    {
        ArgumentNullException.ThrowIfNull(pageImageBytes);
        if (pageImageBytes.Length == 0)
            return null;

        using var data = SKData.CreateCopy(pageImageBytes);
        using var decoded = SKBitmap.Decode(data);
        if (decoded is null || decoded.Width <= 0 || decoded.Height <= 0)
            return null;

        var origW = decoded.Width;
        var origH = decoded.Height;
        var scale = MathF.Min(1f, (float)_maxWorkingDimension / Math.Max(origW, origH));
        var workW = Math.Max(1, (int)MathF.Round(origW * scale));
        var workH = Math.Max(1, (int)MathF.Round(origH * scale));

        var startX = Math.Clamp((int)Math.Round(clickPoint.X * scale), 0, workW - 1);
        var startY = Math.Clamp((int)Math.Round(clickPoint.Y * scale), 0, workH - 1);

        using var workingBitmap = DownscaleBitmap(decoded, workW, workH);
        var pixels = workingBitmap.Pixels;

        // If the user clicked directly on dark lettering ink, snap to the nearest bright background pixel nearby
        if (!TryFindSeedPixel(pixels, workW, workH, startX, startY, out var seedX, out var seedY))
            return null;

        var seedColor = pixels[seedY * workW + seedX];
        var seedLum = Luminance(seedColor);

        var visited = new bool[workW * workH];
        var queue = new Queue<int>(1024);
        var component = new List<int>(1024);

        var seedIdx = seedY * workW + seedX;
        visited[seedIdx] = true;
        queue.Enqueue(seedIdx);

        var minX = seedX;
        var maxX = seedX;
        var minY = seedY;
        var maxY = seedY;
        var maxAllowedPixels = (int)(workW * workH * 0.40);

        while (queue.Count > 0)
        {
            var idx = queue.Dequeue();
            component.Add(idx);
            if (component.Count > maxAllowedPixels)
                return null; // Leaked into full-page background

            var cx = idx % workW;
            var cy = idx / workW;
            if (cx < minX) minX = cx;
            if (cx > maxX) maxX = cx;
            if (cy < minY) minY = cy;
            if (cy > maxY) maxY = cy;

            TryEnqueue(idx - 1, cx > 0);
            TryEnqueue(idx + 1, cx < workW - 1);
            TryEnqueue(idx - workW, cy > 0);
            TryEnqueue(idx + workW, cy < workH - 1);

            void TryEnqueue(int nIdx, bool inBounds)
            {
                if (!inBounds || visited[nIdx])
                    return;

                var nc = pixels[nIdx];
                if (Math.Abs(nc.Red - seedColor.Red) <= _colorTolerance &&
                    Math.Abs(nc.Green - seedColor.Green) <= _colorTolerance &&
                    Math.Abs(nc.Blue - seedColor.Blue) <= _colorTolerance &&
                    Math.Abs(Luminance(nc) - seedLum) <= _colorTolerance * 1.2)
                {
                    visited[nIdx] = true;
                    queue.Enqueue(nIdx);
                }
            }
        }

        var boxW = maxX - minX + 1;
        var boxH = maxY - minY + 1;
        if (boxW < 10 || boxH < 10)
            return null;

        // Fill interior holes (letters inside the bubble)
        var localMask = new bool[boxW * boxH];
        foreach (var idx in component)
        {
            var lx = (idx % workW) - minX;
            var ly = (idx / workW) - minY;
            localMask[ly * boxW + lx] = true;
        }

        var filledMask = FillHoles(localMask, boxW, boxH);

        // Erode mask inward by 2px so the traced contour stays safely inside the white interior
        // and NEVER encroaches on the artist's precious black bubble outline.
        var safeMask = ErodeMask(filledMask, boxW, boxH, radius: 2);
        var activeMask = CountTrue(safeMask) >= 36 ? safeMask : filledMask;

        var filledCount = CountTrue(activeMask);
        var fillRatio = (float)filledCount / (boxW * boxH);
        var invScaleX = (double)origW / workW;
        var invScaleY = (double)origH / workH;

        RegionShape shape;
        RegionType suggestedType;

        if (fillRatio >= 0.85f)
        {
            var insetX = Math.Min(6.0, boxW * invScaleX * 0.035);
            var insetY = Math.Min(6.0, boxH * invScaleY * 0.035);
            shape = new RectShape(
                minX * invScaleX + insetX,
                minY * invScaleY + insetY,
                Math.Max(10, boxW * invScaleX - 2 * insetX),
                Math.Max(10, boxH * invScaleY - 2 * insetY));
            suggestedType = RegionType.Caption;
        }
        else
        {
            var contour = ExtractContourPolygon(activeMask, boxW, boxH, minX, minY, invScaleX, invScaleY);
            shape = contour.Count >= 4
                ? new PolygonShape(contour)
                : new RectShape(minX * invScaleX + 4, minY * invScaleY + 4, Math.Max(10, boxW * invScaleX - 8), Math.Max(10, boxH * invScaleY - 8));
            suggestedType = RegionType.Speech;
        }

        return new DetectedBubble(shape, suggestedType, 0.95f);
    }

    private static bool[] ErodeMask(bool[] mask, int w, int h, int radius)
    {
        var result = new bool[w * h];
        for (var y = radius; y < h - radius; y++)
        {
            for (var x = radius; x < w - radius; x++)
            {
                if (!mask[y * w + x])
                    continue;

                var keep = true;
                for (var dy = -radius; dy <= radius && keep; dy++)
                {
                    var row = (y + dy) * w;
                    for (var dx = -radius; dx <= radius; dx++)
                    {
                        if (!mask[row + x + dx])
                        {
                            keep = false;
                            break;
                        }
                    }
                }
                result[y * w + x] = keep;
            }
        }
        return result;
    }

    private static int CountTrue(bool[] mask)
    {
        var count = 0;
        for (var i = 0; i < mask.Length; i++)
            if (mask[i]) count++;
        return count;
    }

    private static bool TryFindSeedPixel(SKColor[] pixels, int w, int h, int startX, int startY, out int seedX, out int seedY)
    {
        seedX = startX;
        seedY = startY;
        if (Luminance(pixels[startY * w + startX]) >= 135)
            return true;

        // Spiral outward up to 16px to escape a dark letter stroke
        for (var radius = 1; radius <= 16; radius++)
        {
            for (var dy = -radius; dy <= radius; dy++)
            {
                for (var dx = -radius; dx <= radius; dx++)
                {
                    if (Math.Abs(dx) != radius && Math.Abs(dy) != radius)
                        continue;

                    var nx = startX + dx;
                    var ny = startY + dy;
                    if (nx < 0 || ny < 0 || nx >= w || ny >= h)
                        continue;

                    if (Luminance(pixels[ny * w + nx]) >= 145)
                    {
                        seedX = nx;
                        seedY = ny;
                        return true;
                    }
                }
            }
        }

        return true; // Fall back to the clicked pixel itself (supports dark/colored bubbles too)
    }

    private static bool[] FillHoles(bool[] mask, int w, int h)
    {
        var outside = new bool[w * h];
        var q = new Queue<int>(w * 2 + h * 2);

        void EnqueueIfOutside(int x, int y)
        {
            var idx = y * w + x;
            if (!mask[idx] && !outside[idx])
            {
                outside[idx] = true;
                q.Enqueue(idx);
            }
        }

        for (var x = 0; x < w; x++)
        {
            EnqueueIfOutside(x, 0);
            EnqueueIfOutside(x, h - 1);
        }
        for (var y = 0; y < h; y++)
        {
            EnqueueIfOutside(0, y);
            EnqueueIfOutside(w - 1, y);
        }

        while (q.Count > 0)
        {
            var idx = q.Dequeue();
            var cx = idx % w;
            var cy = idx / w;

            if (cx > 0) EnqueueIfOutside(cx - 1, cy);
            if (cx < w - 1) EnqueueIfOutside(cx + 1, cy);
            if (cy > 0) EnqueueIfOutside(cx, cy - 1);
            if (cy < h - 1) EnqueueIfOutside(cx, cy + 1);
        }

        var filled = new bool[w * h];
        for (var i = 0; i < filled.Length; i++)
            filled[i] = !outside[i];

        return filled;
    }

    private static List<Point2D> ExtractContourPolygon(
        bool[] filledMask,
        int boxW,
        int boxH,
        int minX,
        int minY,
        double invScaleX,
        double invScaleY)
    {
        var slices = Math.Clamp(boxH / 4, 10, 28);
        var leftEdge = new List<Point2D>(slices);
        var rightEdge = new List<Point2D>(slices);

        for (var s = 0; s < slices; s++)
        {
            var ly = (int)Math.Round((s + 0.5) * (boxH - 1) / slices);
            ly = Math.Clamp(ly, 0, boxH - 1);

            var firstX = -1;
            var lastX = -1;
            var rowStart = ly * boxW;
            for (var lx = 0; lx < boxW; lx++)
            {
                if (filledMask[rowStart + lx])
                {
                    if (firstX < 0) firstX = lx;
                    lastX = lx;
                }
            }

            if (firstX >= 0 && lastX > firstX)
            {
                var py = (minY + ly) * invScaleY;
                leftEdge.Add(new Point2D((minX + firstX) * invScaleX, py));
                rightEdge.Add(new Point2D((minX + lastX) * invScaleX, py));
            }
        }

        var polygon = new List<Point2D>(rightEdge.Count + leftEdge.Count);
        polygon.AddRange(rightEdge);
        for (var i = leftEdge.Count - 1; i >= 0; i--)
            polygon.Add(leftEdge[i]);

        return polygon;
    }

    private static double Luminance(SKColor c) => 0.299 * c.Red + 0.587 * c.Green + 0.114 * c.Blue;

    private static SKBitmap DownscaleBitmap(SKBitmap source, int targetW, int targetH)
    {
        var info = new SKImageInfo(targetW, targetH, SKColorType.Rgba8888, SKAlphaType.Premul);
        var resized = new SKBitmap(info);
        using var canvas = new SKCanvas(resized);
        using var img = SKImage.FromBitmap(source);
        canvas.DrawImage(img, new SKRect(0, 0, targetW, targetH), new SKSamplingOptions(SKFilterMode.Linear, SKMipmapMode.None));
        return resized;
    }
}
