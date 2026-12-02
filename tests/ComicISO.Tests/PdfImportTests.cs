using System.Text;
using ComicISO.Import;
using SkiaSharp;

namespace ComicISO.Tests;

public class PdfImportTests
{
    [Fact]
    public void ImportFromPath_SinglePagePdf_ImportsValidWebpPageWithExpectedDimensions()
    {
        var tempPdf = Path.Combine(Path.GetTempPath(), $"comiciso-pdf-test-{Guid.NewGuid():N}.pdf");
        try
        {
            CreateSamplePdf(tempPdf, [(400f, 600f, SKColors.CornflowerBlue)]);

            var options = new ImportOptions { PdfTargetWidth = 800, WebpQuality = 90 };
            var package = ComicImporter.ImportFromPath(tempPdf, options);

            Assert.Single(package.Manifest.Pages);
            Assert.Equal("p001", package.Manifest.Metadata.CoverPage);

            var page = package.Manifest.Pages[0];
            Assert.Equal("p001", page.Id);
            Assert.Equal("pages/001.webp", page.File);
            Assert.Equal(800, page.Width);
            Assert.Equal(1200, page.Height);

            Assert.True(package.Pages.TryGetValue("pages/001.webp", out var webpBytes));
            Assert.NotNull(webpBytes);
            AssertWebpHeader(webpBytes);

            using var decoded = SKBitmap.Decode(webpBytes);
            Assert.NotNull(decoded);
            Assert.Equal(page.Width, decoded.Width);
            Assert.Equal(page.Height, decoded.Height);

            // Verify the drawn blue fill is preserved in the rendered WebP
            var center = decoded.GetPixel(decoded.Width / 2, decoded.Height / 2);
            Assert.True(center.Blue > 200 && center.Red < 150,
                $"Expected CornflowerBlue pixel in center, got {center}");
        }
        finally
        {
            if (File.Exists(tempPdf))
                File.Delete(tempPdf);
        }
    }

    [Fact]
    public void RenderPdfPagesToWebp_MultiPagePdf_RendersAllPagesInOrder()
    {
        var tempPdf = Path.Combine(Path.GetTempPath(), $"comiciso-pdf-multi-{Guid.NewGuid():N}.pdf");
        try
        {
            CreateSamplePdf(tempPdf,
            [
                (300f, 450f, SKColors.Crimson),
                (300f, 450f, SKColors.ForestGreen)
            ]);

            var pages = PdfPageImporter.RenderPdfPagesToWebp(tempPdf, targetWidth: 600, webpQuality: 85);

            Assert.Equal(2, pages.Count);

            AssertWebpHeader(pages[0]);
            AssertWebpHeader(pages[1]);

            using var page1 = SKBitmap.Decode(pages[0]);
            using var page2 = SKBitmap.Decode(pages[1]);
            Assert.NotNull(page1);
            Assert.NotNull(page2);

            Assert.Equal(600, page1.Width);
            Assert.Equal(900, page1.Height);
            Assert.Equal(600, page2.Width);
            Assert.Equal(900, page2.Height);

            var p1Pixel = page1.GetPixel(300, 450);
            var p2Pixel = page2.GetPixel(300, 450);
            Assert.True(p1Pixel.Red > 180 && p1Pixel.Green < 80, $"Expected Crimson on page 1, got {p1Pixel}");
            Assert.True(p2Pixel.Green > 100 && p2Pixel.Red < 80, $"Expected ForestGreen on page 2, got {p2Pixel}");
        }
        finally
        {
            if (File.Exists(tempPdf))
                File.Delete(tempPdf);
        }
    }

    private static void CreateSamplePdf(string path, IReadOnlyList<(float Width, float Height, SKColor Color)> pages)
    {
        using var stream = File.Create(path);
        using var document = SKDocument.CreatePdf(stream);

        foreach (var (width, height, color) in pages)
        {
            var canvas = document.BeginPage(width, height);
            using var paint = new SKPaint { Color = color, Style = SKPaintStyle.Fill };
            canvas.DrawRect(0, 0, width, height, paint);
            document.EndPage();
        }

        document.Close();
    }

    private static void AssertWebpHeader(byte[] bytes)
    {
        Assert.True(bytes.Length >= 12, "WebP buffer too small.");
        Assert.Equal("RIFF", Encoding.ASCII.GetString(bytes, 0, 4));
        Assert.Equal("WEBP", Encoding.ASCII.GetString(bytes, 8, 4));
    }
}
