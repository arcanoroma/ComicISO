using ComicISO.Editor;
using ComicISO.Format;
using ComicISO.Format.Models;
using ComicISO.Rendering;
using SkiaSharp;

namespace ComicISO.Tests;

public class ComicFontTests
{
    [Fact]
    public void BuiltInFonts_AllTenLoadAsValidTypefaces()
    {
        Assert.Equal(10, ComicFontCatalog.BuiltInFonts.Count);

        foreach (var font in ComicFontCatalog.BuiltInFonts)
        {
            var bytes = ComicFontCatalog.LoadBuiltInFontBytes(font.Id);
            Assert.NotNull(bytes);
            Assert.True(bytes.Length > 1000, $"Font '{font.Id}' appears unexpectedly small.");

            using var tf = SKTypeface.FromData(SKData.CreateCopy(bytes));
            Assert.NotNull(tf);
        }
    }

    [Fact]
    public void EmbeddedAndCustomFonts_RoundTripInCisoArchiveAndRender()
    {
        var package = new ComicPackage
        {
            Manifest = new ComicManifest
            {
                Metadata = new ComicMetadata { Title = "Font Test", DefaultLanguage = "it" },
                Languages = [new LanguageEntry { Code = "it", Name = "Italiano", File = "locales/it.xml" }],
                Pages = [new PageEntry { Id = "p001", File = "pages/001.webp", Width = 600, Height = 400 }]
            },
            Layout = new ComicLayout
            {
                Styles = [new TextStyle { Id = "dialogue", FontId = "comic-neue", FontSize = 36 }],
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
                                StyleId = "dialogue",
                                Shape = new RectShape(40, 40, 520, 320)
                            }
                        ]
                    }
                ]
            }
        };

        // Embed a built-in comic font and also import a custom font
        var builtIn = ComicFontCatalog.EnsureBuiltInFontEmbedded(package, "comic-neue");
        var bangersBytes = ComicFontCatalog.LoadBuiltInFontBytes("bangers")!;
        var custom = ComicFontCatalog.ImportCustomFont(package, "MyCustomSfx.ttf", bangersBytes);

        Assert.Equal("comic-neue", builtIn.Id);
        Assert.Equal("mycustomsfx", custom.Id);
        Assert.Equal("fonts/MyCustomSfx.ttf", custom.File);

        package.Locales["it"] = new ComicLocale
        {
            Language = "it",
            Entries = [new LocaleEntry { RegionId = "r01", FontId = custom.Id, Content = "KA-BOOM!" }]
        };

        using var surface = SKSurface.Create(new SKImageInfo(600, 400));
        surface.Canvas.Clear(SKColors.White);
        using var img = surface.Snapshot();
        package.Pages["pages/001.webp"] = img.Encode(SKEncodedImageFormat.Webp, 90).ToArray();

        using var ms = new MemoryStream();
        ComicArchiveWriter.Save(package, ms);
        ms.Position = 0;

        using var reader = ComicArchiveReader.Open(ms, leaveOpen: true);
        Assert.Equal(2, reader.Manifest.Fonts.Count);
        Assert.NotNull(reader.ReadFontBytes("comic-neue"));
        Assert.NotNull(reader.ReadFontBytes(custom.Id));

        var renderer = new ComicPageRenderer();
        using var bmp = renderer.RenderPageToBitmap(reader, "p001", "it");
        Assert.Equal(600, bmp.Width);
        Assert.Equal(400, bmp.Height);
    }
}
