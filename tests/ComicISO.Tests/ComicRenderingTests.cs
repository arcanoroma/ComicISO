using ComicISO.Format;
using ComicISO.Format.Models;
using ComicISO.Rendering;
using SkiaSharp;

namespace ComicISO.Tests;

public class ComicRenderingTests
{
    [Fact]
    public void RichTextParser_ParsesBoldItalicColorAndLineBreaks()
    {
        var spans = RichTextParser.Parse("Hello <b>bold</b> and <i >italic</i><br/><span color=\"#FF0000\">red</span>");

        Assert.Equal(6, spans.Count);
        Assert.Equal("Hello ", spans[0].Text);
        Assert.False(spans[0].Bold);

        Assert.Equal("bold", spans[1].Text);
        Assert.True(spans[1].Bold);

        Assert.Equal("italic", spans[3].Text);
        Assert.True(spans[3].Italic);

        Assert.True(spans[4].IsLineBreak);

        Assert.Equal("red", spans[5].Text);
        Assert.Equal("#FF0000", spans[5].ColorHex);
    }

    [Fact]
    public void RenderPageToBitmap_DifferentLanguagesProduceDifferentRenderedPixels()
    {
        var package = CreateDrawableComicPackage();

        using var ms = new MemoryStream();
        ComicArchiveWriter.Save(package, ms);
        ms.Position = 0;

        using var reader = ComicArchiveReader.Open(ms, leaveOpen: true);
        var renderer = new ComicPageRenderer();

        using var itBitmap = renderer.RenderPageToBitmap(reader, "p001", "it", targetWidth: 600);
        using var enBitmap = renderer.RenderPageToBitmap(reader, "p001", "en", targetWidth: 600);

        Assert.Equal(600, itBitmap.Width);
        Assert.Equal(900, itBitmap.Height);
        Assert.Equal(600, enBitmap.Width);
        Assert.Equal(900, enBitmap.Height);

        // Verify that rendering Italian vs English actually changes pixels inside the speech bubble
        var itBytes = itBitmap.Bytes;
        var enBytes = enBitmap.Bytes;
        Assert.False(itBytes.SequenceEqual(enBytes), "Rendered bitmaps for 'it' and 'en' should differ.");
    }

    private static ComicPackage CreateDrawableComicPackage()
    {
        // Generate a real clean WebP comic page with a white speech bubble
        using var surface = SKSurface.Create(new SKImageInfo(800, 1200));
        var canvas = surface.Canvas;
        canvas.Clear(new SKColor(235, 240, 248));

        using var bubbleFill = new SKPaint { Color = SKColors.White, Style = SKPaintStyle.Fill, IsAntialias = true };
        using var bubbleStroke = new SKPaint { Color = SKColors.Black, Style = SKPaintStyle.Stroke, StrokeWidth = 4, IsAntialias = true };
        var bubbleRect = new SKRect(100, 100, 700, 380);
        canvas.DrawOval(bubbleRect, bubbleFill);
        canvas.DrawOval(bubbleRect, bubbleStroke);

        using var image = surface.Snapshot();
        using var encoded = image.Encode(SKEncodedImageFormat.Webp, 90);
        var pageBytes = encoded.ToArray();

        var package = new ComicPackage
        {
            Manifest = new ComicManifest
            {
                Metadata = new ComicMetadata { Title = "Render Test", DefaultLanguage = "it" },
                Languages =
                [
                    new LanguageEntry { Code = "it", Name = "Italiano", File = "locales/it.xml" },
                    new LanguageEntry { Code = "en", Name = "English", File = "locales/en.xml" }
                ],
                Pages = [new PageEntry { Id = "p001", File = "pages/001.webp", Width = 800, Height = 1200 }]
            },
            Layout = new ComicLayout
            {
                Styles = [new TextStyle { Id = "dialogue", FontSize = 36, Uppercase = true }],
                Pages =
                [
                    new PageLayout
                    {
                        PageId = "p001",
                        Regions =
                        [
                            new TextRegion
                            {
                                Id = "r01",
                                Type = RegionType.Speech,
                                StyleId = "dialogue",
                                Shape = new EllipseShape(400, 240, 280, 120),
                                Padding = new RegionPadding(16, 20, 16, 20)
                            }
                        ]
                    }
                ]
            }
        };

        package.Locales["it"] = new ComicLocale
        {
            Language = "it",
            Entries = [new LocaleEntry { RegionId = "r01", Content = "Benvenuto in <b>ComicISO</b>!" }]
        };
        package.Locales["en"] = new ComicLocale
        {
            Language = "en",
            Entries = [new LocaleEntry { RegionId = "r01", Content = "Welcome to <b>ComicISO</b>!" }]
        };
        package.Pages["pages/001.webp"] = pageBytes;

        return package;
    }
}
