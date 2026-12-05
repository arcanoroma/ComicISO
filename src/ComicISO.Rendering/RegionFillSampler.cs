using ComicISO.Format.Models;
using SkiaSharp;

namespace ComicISO.Rendering;

/// <summary>Finds the most common interior color, including dark and colored balloons.</summary>
public static class RegionFillSampler
{
    public static SKColor SampleDominantColor(SKBitmap artwork, RegionShape shape, int logicalWidth = 0, int logicalHeight = 0)
    {
        ArgumentNullException.ThrowIfNull(artwork);
        ArgumentNullException.ThrowIfNull(shape);
        var bounds = ShapeGeometry.GetBounds(shape);
        if (bounds.IsEmpty)
            return SKColors.White;

        var scaleX = logicalWidth > 0 ? (double)artwork.Width / logicalWidth : 1;
        var scaleY = logicalHeight > 0 ? (double)artwork.Height / logicalHeight : 1;
        using var path = ShapeGeometry.CreatePath(shape);
        var columns = Math.Clamp((int)Math.Ceiling(bounds.Width), 1, 64);
        var rows = Math.Clamp((int)Math.Ceiling(bounds.Height), 1, 64);
        var colors = new Dictionary<int, (int Count, long R, long G, long B)>();
        for (var row = 0; row < rows; row++)
        {
            var y = bounds.Top + (row + 0.5f) * bounds.Height / rows;
            for (var column = 0; column < columns; column++)
            {
                var x = bounds.Left + (column + 0.5f) * bounds.Width / columns;
                if (!path.Contains(x, y))
                    continue;
                var pixelX = (int)(x * scaleX);
                var pixelY = (int)(y * scaleY);
                if (pixelX < 0 || pixelY < 0 || pixelX >= artwork.Width || pixelY >= artwork.Height)
                    continue;
                var color = artwork.GetPixel(pixelX, pixelY);
                if (color.Alpha < 128)
                    continue;

                // Quantization keeps JPEG noise together; averaging retains the actual fill color.
                var key = ((color.Red >> 4) << 8) | ((color.Green >> 4) << 4) | (color.Blue >> 4);
                colors.TryGetValue(key, out var aggregate);
                colors[key] = (aggregate.Count + 1, aggregate.R + color.Red, aggregate.G + color.Green, aggregate.B + color.Blue);
            }
        }

        if (colors.Count == 0)
            return SKColors.White;
        var dominant = colors.Values.MaxBy(color => color.Count);
        return new SKColor((byte)(dominant.R / dominant.Count), (byte)(dominant.G / dominant.Count), (byte)(dominant.B / dominant.Count));
    }
}
