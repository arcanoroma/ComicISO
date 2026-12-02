using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using SkiaSharp;

namespace ComicISO.Editor;

/// <summary>
/// Professional 24x24 vector SVG icons (Lucide / Figma design language)
/// for the Photoshop-style square tool strip.
/// </summary>
public static class EditorIcons
{
    public static PathIcon Create(string pathData, double size = 20) => new()
    {
        Data = StreamGeometry.Parse(pathData),
        Width = size,
        Height = size
    };

    /// <summary>
    /// Renders a crisp 32x32 Photoshop-style Magic Wand cursor with dark outline,
    /// white wand body, and gold sparkles, with the hotspot pinned to the glowing tip (7, 7).
    /// </summary>
    public static Cursor CreateMagicWandCursor()
    {
        using var surface = SKSurface.Create(new SKImageInfo(32, 32, SKColorType.Rgba8888, SKAlphaType.Premul));
        var c = surface.Canvas;
        c.Clear(SKColors.Transparent);

        // Wand shaft pointing top-left (tip at 7,7 -> handle at 26,26)
        using var wandBuilder = new SKPathBuilder();
        wandBuilder.MoveTo(7, 9);
        wandBuilder.LineTo(9, 7);
        wandBuilder.LineTo(27, 25);
        wandBuilder.LineTo(25, 27);
        wandBuilder.Close();
        using var wandPath = wandBuilder.Detach();

        using var outlinePaint = new SKPaint
        {
            Color = SKColors.Black,
            Style = SKPaintStyle.Stroke,
            StrokeWidth = 2.6f,
            StrokeJoin = SKStrokeJoin.Round,
            IsAntialias = true
        };
        using var whiteFill = new SKPaint
        {
            Color = SKColors.White,
            Style = SKPaintStyle.Fill,
            IsAntialias = true
        };
        using var tipFill = new SKPaint
        {
            Color = new SKColor(255, 215, 0),
            Style = SKPaintStyle.Fill,
            IsAntialias = true
        };

        // Draw shaft
        c.DrawPath(wandPath, outlinePaint);
        c.DrawPath(wandPath, whiteFill);

        // Glowing wand tip band
        using var tipBuilder = new SKPathBuilder();
        tipBuilder.MoveTo(7, 9);
        tipBuilder.LineTo(9, 7);
        tipBuilder.LineTo(13, 11);
        tipBuilder.LineTo(11, 13);
        tipBuilder.Close();
        using var tipPath = tipBuilder.Detach();
        c.DrawPath(tipPath, tipFill);

        // Sparkle rays around the tip (7, 7)
        using var rayOutline = new SKPaint { Color = SKColors.Black, StrokeWidth = 2.6f, StrokeCap = SKStrokeCap.Round, IsAntialias = true };
        using var rayGold = new SKPaint { Color = new SKColor(255, 220, 40), StrokeWidth = 1.5f, StrokeCap = SKStrokeCap.Round, IsAntialias = true };

        (float x1, float y1, float x2, float y2)[] rays =
        [
            (7, 1, 7, 4),
            (1, 7, 4, 7),
            (11, 2, 10, 4.5f),
            (2, 11, 4.5f, 10),
            (13, 6, 15.5f, 5),
            (6, 13, 5, 15.5f)
        ];

        foreach (var (x1, y1, x2, y2) in rays)
        {
            c.DrawLine(x1, y1, x2, y2, rayOutline);
            c.DrawLine(x1, y1, x2, y2, rayGold);
        }

        using var img = surface.Snapshot();
        using var png = img.Encode(SKEncodedImageFormat.Png, 100);
        using var ms = new MemoryStream(png.ToArray());
        var bmp = new Bitmap(ms);
        return new Cursor(bmp, new PixelPoint(7, 7));
    }

    // Magic Wand with 4-point sparkles (Material / Lucide AutoFixHigh silhouette, 24x24)
    public const string MagicWand =
        "M20,7 L20.94,4.94 L23,4 L20.94,3.06 L20,1 L19.06,3.06 L17,4 L19.06,4.94 Z " +
        "M8.5,7 L9.44,4.94 L11.5,4 L9.44,3.06 L8.5,1 L7.56,3.06 L5.5,4 L7.56,4.94 Z " +
        "M20,12.5 L19.06,14.56 L17,15.5 L19.06,16.44 L20,18.5 L20.94,16.44 L23,15.5 L20.94,14.56 Z " +
        "M17.71,9.12 L14.88,6.29 C14.49,5.9 13.86,5.9 13.47,6.29 L2.29,17.47 C1.9,17.86 1.9,18.49 2.29,18.88 L5.12,21.71 C5.51,22.1 6.14,22.1 6.53,21.71 L17.71,10.53 C18.1,10.14 18.1,9.51 17.71,9.12 Z " +
        "M14.17,11.24 L12.76,9.83 L14.17,8.42 L15.58,9.83 Z";

    // Adobe / Figma Pen Tool nib with collar and ink hole (24x24)
    public const string PenTool =
        "M12,2 C12.35,2 12.68,2.18 12.86,2.49 L19.2,13.1 C19.45,13.52 19.38,14.05 19.03,14.39 L16.5,16.92 L16.5,20 C16.5,20.55 16.05,21 15.5,21 L8.5,21 C7.95,21 7.5,20.55 7.5,20 L7.5,16.92 L4.97,14.39 C4.62,14.05 4.55,13.52 4.8,13.1 L11.14,2.49 C11.32,2.18 11.65,2 12,2 Z " +
        "M11.25,5.6 L6.95,13.35 L9.3,15.7 L14.7,15.7 L17.05,13.35 L12.75,5.6 L12.75,10.12 C13.48,10.42 14,11.14 14,12 C14,13.1 13.1,14 12,14 C10.9,14 10,13.1 10,12 C10,11.14 10.52,10.42 11.25,10.12 Z " +
        "M9.5,17.5 L9.5,19 L14.5,19 L14.5,17.5 Z";

    // Typography "T" with serif feet (visible text state, 24x24)
    public const string TextVisible =
        "M4,5 C4,4.45 4.45,4 5,4 L19,4 C19.55,4 20,4.45 20,5 L20,8.2 C20,8.75 19.55,9.2 19,9.2 C18.45,9.2 18,8.75 18,8.2 L18,6.2 L13.2,6.2 L13.2,17.8 L15.5,17.8 C16.05,17.8 16.5,18.25 16.5,18.8 C16.5,19.35 16.05,19.8 15.5,19.8 L8.5,19.8 C7.95,19.8 7.5,19.35 7.5,18.8 C7.5,18.25 7.95,17.8 8.5,17.8 L10.8,17.8 L10.8,6.2 L6,6.2 L6,8.2 C6,8.75 5.55,9.2 5,9.2 C4.45,9.2 4,8.75 4,8.2 Z";

    // Typography "T" slashed (hidden text state, 24x24)
    public const string TextHidden =
        "M3.27,2 L2,3.27 L6.73,8 L6,8 L6,6.2 L4,6.2 L4,5 C4,4.78 4.07,4.58 4.19,4.42 L3.27,2 Z " +
        "M10.8,11.9 L10.8,17.8 L8.5,17.8 C7.95,17.8 7.5,18.25 7.5,18.8 C7.5,19.35 7.95,19.8 8.5,19.8 L15.5,19.8 C16.05,19.8 16.5,19.35 16.5,18.8 C16.5,18.25 16.05,17.8 15.5,17.8 L13.2,17.8 L13.2,14.3 L19.73,20.83 L21,19.56 L3.27,1.83 L2,3.1 Z " +
        "M9.7,4 L19,4 C19.55,4 20,4.45 20,5 L20,8.2 C20,8.75 19.55,9.2 19,9.2 C18.45,9.2 18,8.75 18,8.2 L18,6.2 L13.2,6.2 L13.2,9.2 L11.4,7.4 L11.4,6.2 L9.7,4 Z";

    // Dashed contour selection frame (borders visible, 24x24)
    public const string BordersVisible =
        "M5,3 C3.9,3 3,3.9 3,5 L3,7 L5,7 L5,5 L7,5 L7,3 Z " +
        "M9,3 L11.5,3 L11.5,5 L9,5 Z M13.5,3 L16,3 L16,5 L13.5,5 Z " +
        "M17,3 L17,5 L19,5 L19,7 L21,7 L21,5 C21,3.9 20.1,3 19,3 Z " +
        "M3,9 L5,9 L5,11.5 L3,11.5 Z M3,13.5 L5,13.5 L5,16 L3,16 Z " +
        "M19,9 L21,9 L21,11.5 L19,11.5 Z M19,13.5 L21,13.5 L21,16 L19,16 Z " +
        "M3,17 L3,19 C3,20.1 3.9,21 5,21 L7,21 L7,19 L5,19 L5,17 Z " +
        "M9,19 L11.5,19 L11.5,21 L9,21 Z M13.5,19 L16,19 L16,21 L13.5,21 Z " +
        "M19,17 L19,19 L17,19 L17,21 L19,21 C20.1,21 21,20.1 21,19 L21,17 Z";

    // Dashed contour frame slashed (borders hidden, 24x24)
    public const string BordersHidden =
        "M2.81,2.81 L1.39,4.22 L3,5.83 L3,7 L5,7 L5,7.83 L16.17,19 L13.5,19 L13.5,21 L16,21 L16,19.83 L19.78,23.61 L21.19,22.19 Z " +
        "M9,3 L11.5,3 L11.5,5 L9,5 Z M13.5,3 L16,3 L16,5 L13.5,5 Z " +
        "M17,3 L17,5 L19,5 L19,7 L21,7 L21,5 C21,3.9 20.1,3 19,3 Z " +
        "M19,9 L21,9 L21,11.5 L19,11.5 Z M19,13.5 L21,13.5 L21,16 L19,16 Z " +
        "M3,9 L5,9 L5,11.5 L3,11.5 Z M3,13.5 L5,13.5 L5,16 L3,16 Z " +
        "M3,17 L3,19 C3,20.1 3.9,21 5,21 L7,21 L7,19 L5,19 L5,17 Z " +
        "M9,19 L11.5,19 L11.5,21 L9,21 Z";
}
