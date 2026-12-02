using System.Runtime.InteropServices;
using Docnet.Core;
using Docnet.Core.Models;
using SkiaSharp;

namespace ComicISO.Import;

/// <summary>
/// Rasterizes PDF pages into images using PDFium (via Docnet.Core) and encodes them with SkiaSharp.
/// </summary>
public static class PdfPageImporter
{
    /// <summary>
    /// Renders all pages of a PDF file to WebP-encoded byte arrays.
    /// </summary>
    /// <param name="pdfPath">Path to the source PDF file.</param>
    /// <param name="targetWidth">Target width in pixels for the rendered pages (aspect ratio is preserved).</param>
    /// <param name="webpQuality">WebP encoding quality (1-100).</param>
    /// <returns>List of WebP-encoded page images in document order.</returns>
    public static IReadOnlyList<byte[]> RenderPdfPagesToWebp(
        string pdfPath,
        int targetWidth = 1600,
        int webpQuality = 90,
        IProgress<ImportProgress>? progress = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(pdfPath);
        if (!File.Exists(pdfPath))
            throw new FileNotFoundException($"PDF file not found: {pdfPath}", pdfPath);
        if (targetWidth <= 0)
            throw new ArgumentOutOfRangeException(nameof(targetWidth), "Target width must be positive.");

        var clampedQuality = Math.Clamp(webpQuality, 1, 100);
        var maxDim = targetWidth > int.MaxValue / 2 ? int.MaxValue : targetWidth * 2;
        var dimensions = new PageDimensions(targetWidth, maxDim);

        var pages = new List<byte[]>();

        using var docReader = DocLib.Instance.GetDocReader(pdfPath, dimensions);
        var pageCount = docReader.GetPageCount();
        progress?.Report(new ImportProgress(0, pageCount, $"Rendering PDF (0 / {pageCount} pages)..."));

        for (var i = 0; i < pageCount; i++)
        {
            using var pageReader = docReader.GetPageReader(i);
            var width = pageReader.GetPageWidth();
            var height = pageReader.GetPageHeight();
            var rawBgra = pageReader.GetImage();

            var expectedBytes = width * height * 4;
            if (width <= 0 || height <= 0 || rawBgra is null || rawBgra.Length < expectedBytes)
                continue;

            var srcInfo = new SKImageInfo(width, height, SKColorType.Bgra8888, SKAlphaType.Premul);
            using var bitmap = new SKBitmap(srcInfo);
            Marshal.Copy(rawBgra, 0, bitmap.GetPixels(), expectedBytes);

            var dstInfo = new SKImageInfo(width, height, SKColorType.Bgra8888, SKAlphaType.Opaque);
            using var surface = SKSurface.Create(dstInfo);
            surface.Canvas.Clear(SKColors.White);
            using var srcImage = SKImage.FromBitmap(bitmap);
            surface.Canvas.DrawImage(srcImage, new SKRect(0, 0, width, height), new SKSamplingOptions(SKFilterMode.Linear, SKMipmapMode.None));

            using var image = surface.Snapshot();
            using var encoded = image.Encode(SKEncodedImageFormat.Webp, clampedQuality);
            var webpBytes = encoded.ToArray();
            pages.Add(webpBytes);

            if (progress is not null)
            {
                var pageNum = pages.Count;
                var thumb = ComicImporter.CreateThumbnailPng(image);
                var pageData = new ImportedPageData(pageNum, $"p{pageNum:D3}", $"pages/{pageNum:D3}.webp", width, height, webpBytes, thumb);
                progress.Report(new ImportProgress(i + 1, pageCount, $"Rendering PDF page {i + 1} / {pageCount}...", thumb, pageData));
            }
        }

        return pages;
    }
}
