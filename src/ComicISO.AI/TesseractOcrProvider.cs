using System.Text.RegularExpressions;
using ComicISO.Format.Models;
using ComicISO.Rendering;
using SkiaSharp;
using Tesseract;

namespace ComicISO.AI;

/// <summary>
/// Offline OCR provider powered by Tesseract 5.
/// Masks the exact bubble shape (so panel art outside the bubble is ignored),
/// upscales small crops for crisp comic lettering recognition, and returns cleaned dialogue text.
/// </summary>
public sealed partial class TesseractOcrProvider : IOcrProvider
{
    // Native Tesseract/Leptonica is not thread-safe for concurrent engine instances on Windows
    private static readonly object NativeOcrLock = new();
    private readonly string _tessDataPath;

    public TesseractOcrProvider(string? tessDataPath = null)
    {
        _tessDataPath = tessDataPath
            ?? Path.Combine(AppContext.BaseDirectory, "tessdata");
    }

    public string RecognizeText(byte[] pageImageBytes, RegionShape region, string? languageHint = null)
    {
        ArgumentNullException.ThrowIfNull(pageImageBytes);
        ArgumentNullException.ThrowIfNull(region);

        if (pageImageBytes.Length == 0 || !Directory.Exists(_tessDataPath))
            return string.Empty;

        var tessLang = ResolveLanguage(languageHint);
        if (string.IsNullOrEmpty(tessLang))
            return string.Empty;

        var cropPng = CropAndMaskRegionToPng(pageImageBytes, region);
        if (cropPng is null)
            return string.Empty;

        try
        {
            lock (NativeOcrLock)
            {
                using var engine = new TesseractEngine(_tessDataPath, tessLang, EngineMode.Default);
                using var pix = Pix.LoadFromMemory(cropPng);
                using var page = engine.Process(pix, PageSegMode.Auto);
                var raw = page.GetText();
                return CleanOcrText(raw);
            }
        }
        catch
        {
            // Gracefully fall back on environments where native Tesseract binaries are unavailable
            return string.Empty;
        }
    }

    private string ResolveLanguage(string? languageHint)
    {
        var preferred = (languageHint ?? string.Empty).Trim().ToLowerInvariant() switch
        {
            "it" or "ita" or "it-it" => "ita",
            "en" or "eng" or "en-us" or "en-gb" => "eng",
            "es" or "spa" => "spa",
            "fr" or "fra" => "fra",
            "de" or "deu" => "deu",
            _ => "ita"
        };

        if (File.Exists(Path.Combine(_tessDataPath, $"{preferred}.traineddata")))
            return preferred;

        if (File.Exists(Path.Combine(_tessDataPath, "eng.traineddata")))
            return "eng";

        var firstAvailable = Directory.EnumerateFiles(_tessDataPath, "*.traineddata").FirstOrDefault();
        return firstAvailable is not null ? Path.GetFileNameWithoutExtension(firstAvailable) : string.Empty;
    }

    private static byte[]? CropAndMaskRegionToPng(byte[] pageImageBytes, RegionShape region)
    {
        using var data = SKData.CreateCopy(pageImageBytes);
        using var srcImage = SKImage.FromEncodedData(data);
        if (srcImage is null)
            return null;

        var bounds = ShapeGeometry.GetBounds(region);
        if (bounds.IsEmpty)
            return null;

        var x = Math.Max(0, (int)MathF.Floor(bounds.Left));
        var y = Math.Max(0, (int)MathF.Floor(bounds.Top));
        var r = Math.Min(srcImage.Width, (int)MathF.Ceiling(bounds.Right));
        var b = Math.Min(srcImage.Height, (int)MathF.Ceiling(bounds.Bottom));
        var w = r - x;
        var h = b - y;
        if (w < 8 || h < 8)
            return null;

        // Upscale small bubbles so Tesseract reads comic lettering accurately
        var scale = h < 180 ? MathF.Min(2.5f, 220f / h) : 1.0f;
        var margin = 12;
        var outW = (int)MathF.Ceiling(w * scale) + margin * 2;
        var outH = (int)MathF.Ceiling(h * scale) + margin * 2;

        using var surface = SKSurface.Create(new SKImageInfo(outW, outH, SKColorType.Rgba8888, SKAlphaType.Opaque));
        var canvas = surface.Canvas;
        canvas.Clear(SKColors.White);

        canvas.Save();
        canvas.Translate(margin, margin);
        canvas.Scale(scale, scale);
        canvas.Translate(-x, -y);

        using var clipPath = ShapeGeometry.CreatePath(region);
        canvas.ClipPath(clipPath, antialias: true);
        canvas.DrawImage(srcImage, new SKRect(0, 0, srcImage.Width, srcImage.Height), new SKSamplingOptions(SKFilterMode.Linear, SKMipmapMode.None));
        canvas.Restore();

        using var snapshot = surface.Snapshot();
        using var encoded = snapshot.Encode(SKEncodedImageFormat.Png, 100);
        return encoded.ToArray();
    }

    private static string CleanOcrText(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw))
            return string.Empty;

        var normalized = raw.Replace("\r\n", "\n").Replace('\r', '\n').Trim();
        // Join single line breaks inside a speech bubble into clean flowing text
        normalized = MultiWhitespaceRegex().Replace(normalized, " ");
        return normalized.Trim();
    }

    [GeneratedRegex(@"\s+")]
    private static partial Regex MultiWhitespaceRegex();
}
