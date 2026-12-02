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
/// Built-in speech bubble cleaner that samples the dominant background color along the
/// inner perimeter of the region (ignoring dark ink pixels) and cleanly fills the bubble interior.
/// </summary>
public sealed class SmartFillBubbleCleaner : IInpaintingProvider
{
    public byte[] CleanRegion(byte[] pageImageBytes, RegionShape shape, SKColor? overrideColor = null)
    {
        using var data = SKData.CreateCopy(pageImageBytes);
        using var decoded = SKBitmap.Decode(data)
            ?? throw new InvalidDataException("Could not decode comic page image.");

        var fillColor = overrideColor ?? SampleDominantBackgroundColor(decoded, shape);

        using var surface = SKSurface.Create(new SKImageInfo(decoded.Width, decoded.Height, SKColorType.Rgba8888, SKAlphaType.Premul));
        var canvas = surface.Canvas;
        using var baseImage = SKImage.FromBitmap(decoded);
        canvas.DrawImage(baseImage, new SKRect(0, 0, decoded.Width, decoded.Height), new SKSamplingOptions(SKFilterMode.Linear, SKMipmapMode.None));

        using var path = ShapeGeometry.CreatePath(shape);
        using var fillPaint = new SKPaint
        {
            Color = fillColor,
            Style = SKPaintStyle.Fill,
            IsAntialias = true
        };

        canvas.DrawPath(path, fillPaint);

        using var snapshot = surface.Snapshot();
        using var encoded = snapshot.Encode(SKEncodedImageFormat.Webp, 92);
        return encoded.ToArray();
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

            var inset = MathF.Min(6f, MathF.Max(1f, (right - left) * 0.08f));
            var lx = (int)Math.Clamp(left + inset, 0, bitmap.Width - 1);
            var rx = (int)Math.Clamp(right - inset, 0, bitmap.Width - 1);

            samples.Add(bitmap.GetPixel(lx, y));
            samples.Add(bitmap.GetPixel(rx, y));
        }

        if (samples.Count == 0)
            return SKColors.White;

        // Sort by luminance and pick the 75th percentile pixel to naturally reject dark text/ink pixels
        samples.Sort((a, b) => Luminance(a).CompareTo(Luminance(b)));
        return samples[(int)(samples.Count * 0.75)];
    }

    private static double Luminance(SKColor c) => 0.299 * c.Red + 0.587 * c.Green + 0.114 * c.Blue;
}
