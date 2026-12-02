using System.IO.Compression;
using ComicISO.Format.Models;
using ComicISO.Import;
using SkiaSharp;

namespace ComicISO.Tests;

public class ComicImportTests
{
    [Fact]
    public void NaturalSortComparer_OrdersPageNumbersNaturally()
    {
        var input = new[] { "page10.png", "page2.png", "page1.png", "page20.png" };
        Array.Sort(input, NaturalSortComparer.Instance);

        Assert.Equal(["page1.png", "page2.png", "page10.png", "page20.png"], input);
    }

    [Fact]
    public void ImportFromPath_CbzArchive_ImportsPagesInNaturalOrderAsWebp()
    {
        var tempCbz = Path.Combine(Path.GetTempPath(), $"comiciso-test-{Guid.NewGuid():N}.cbz");
        try
        {
            using (var zip = ZipFile.Open(tempCbz, ZipArchiveMode.Create))
            {
                AddSolidPng(zip, "page10.png", 400, 600, SKColors.Blue);
                AddSolidPng(zip, "page2.png", 300, 500, SKColors.Red);
            }

            var package = ComicImporter.ImportFromPath(tempCbz);

            Assert.Equal(2, package.Manifest.Pages.Count);
            // page2.png (300x500) must come before page10.png (400x600)
            Assert.Equal(300, package.Manifest.Pages[0].Width);
            Assert.Equal(400, package.Manifest.Pages[1].Width);
            Assert.Equal("pages/001.webp", package.Manifest.Pages[0].File);
            Assert.True(package.Pages.ContainsKey("pages/001.webp"));
            Assert.True(package.Pages.ContainsKey("pages/002.webp"));
        }
        finally
        {
            if (File.Exists(tempCbz))
                File.Delete(tempCbz);
        }
    }

    [Fact]
    public void SmartFillBubbleCleaner_ErasesDarkTextInsideLightBubble()
    {
        // Draw a white bubble with a black rectangle representing original scanned text in the center
        using var surface = SKSurface.Create(new SKImageInfo(400, 400));
        var c = surface.Canvas;
        c.Clear(SKColors.Gray);

        using var white = new SKPaint { Color = SKColors.White, Style = SKPaintStyle.Fill };
        using var black = new SKPaint { Color = SKColors.Black, Style = SKPaintStyle.Fill };
        c.DrawRect(new SKRect(50, 50, 350, 350), white);
        c.DrawRect(new SKRect(150, 150, 250, 250), black); // "text"

        using var img = surface.Snapshot();
        var originalBytes = img.Encode(SKEncodedImageFormat.Png, 100).ToArray();

        var cleaner = new SmartFillBubbleCleaner();
        var cleanedBytes = cleaner.CleanRegion(originalBytes, new RectShape(60, 60, 280, 280));

        using var cleanedBmp = SKBitmap.Decode(cleanedBytes);
        var centerPixel = cleanedBmp.GetPixel(200, 200);

        // Center pixel should now be near-white instead of black!
        Assert.True(centerPixel.Red > 240 && centerPixel.Green > 240 && centerPixel.Blue > 240,
            $"Expected cleaned center pixel to be white, got {centerPixel}");
    }

    [Fact]
    public void SmartFillBubbleCleaner_ProtectsBlackBubbleBorderEvenWhenSelectionOverlapsOutline()
    {
        using var surface = SKSurface.Create(new SKImageInfo(400, 400));
        var c = surface.Canvas;
        c.Clear(SKColors.Gray);

        using var white = new SKPaint { Color = SKColors.White, Style = SKPaintStyle.Fill };
        using var border = new SKPaint { Color = SKColors.Black, Style = SKPaintStyle.Stroke, StrokeWidth = 6 };
        using var blackText = new SKPaint { Color = SKColors.Black, Style = SKPaintStyle.Fill };

        // Bubble with black border at x=80..320, y=80..320
        c.DrawRect(new SKRect(80, 80, 320, 320), white);
        c.DrawRect(new SKRect(80, 80, 320, 320), border);
        // Interior text at center
        c.DrawRect(new SKRect(160, 175, 240, 225), blackText);

        using var img = surface.Snapshot();
        var originalBytes = img.Encode(SKEncodedImageFormat.Png, 100).ToArray();

        // Intentionally pass a sloppy selection overlapping the black border!
        var cleaner = new SmartFillBubbleCleaner();
        var cleanedBytes = cleaner.CleanRegion(originalBytes, new RectShape(78, 78, 244, 244));

        using var cleanedBmp = SKBitmap.Decode(cleanedBytes);
        var centerPixel = cleanedBmp.GetPixel(200, 200);
        var borderPixel = cleanedBmp.GetPixel(80, 200);

        Assert.True(centerPixel.Red > 235 && centerPixel.Green > 235 && centerPixel.Blue > 235,
            $"Interior text should be erased, got {centerPixel}");
        Assert.True(borderPixel.Red < 40 && borderPixel.Green < 40 && borderPixel.Blue < 40,
            $"Black bubble border must be protected, got {borderPixel}");
    }

    private static void AddSolidPng(ZipArchive zip, string name, int w, int h, SKColor color)
    {
        using var surface = SKSurface.Create(new SKImageInfo(w, h));
        surface.Canvas.Clear(color);
        using var img = surface.Snapshot();
        var bytes = img.Encode(SKEncodedImageFormat.Png, 100).ToArray();

        var entry = zip.CreateEntry(name);
        using var s = entry.Open();
        s.Write(bytes, 0, bytes.Length);
    }
}
