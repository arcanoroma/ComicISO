using ComicISO.Editor;
using ComicISO.Format;
using ComicISO.Format.Models;
using ComicISO.Rendering;
using SkiaSharp;

namespace ComicISO.Tests;

public class ComicFontTests
{
    [Fact]
    public void BuiltInFonts_AllTwelveLoadAsValidTypefaces()
    {
        Assert.Equal(12, ComicFontCatalog.BuiltInFonts.Count);

        foreach (var font in ComicFontCatalog.BuiltInFonts)
        {
            var bytes = ComicFontCatalog.LoadBuiltInFontBytes(font.Id);
            Assert.NotNull(bytes);
            Assert.True(bytes.Length > 1000, $"Font '{font.Id}' appears unexpectedly small.");

            using var tf = SKTypeface.FromData(SKData.CreateCopy(bytes));
            Assert.NotNull(tf);
        }
    }

    [Theory]
    [InlineData("bad-comic", "Bad Comic", "BadComic-OFL.txt")]
    [InlineData("balsamiq-sans", "Balsamiq Sans", "BalsamiqSans-OFL.txt")]
    public void NewDialogueFonts_RenderAndRetainTheirLicensesAfterReopening(string fontId, string family, string licenseFile)
    {
        var package = new ComicPackage();
        var font = ComicFontCatalog.EnsureBuiltInFontEmbedded(package, fontId);
        ComicFontCatalog.EnsureBuiltInFontEmbedded(package, fontId);
        Assert.Single(package.Manifest.Fonts);
        var licensePath = $"fonts/licenses/{licenseFile}";
        var licenseBytes = package.Fonts[licensePath];
        var licenseText = System.Text.Encoding.UTF8.GetString(licenseBytes);
        Assert.Contains("Copyright", licenseText);
        Assert.Contains("SIL OPEN FONT LICENSE", licenseText);

        using var stream = new MemoryStream();
        ComicArchiveWriter.Save(package, stream);
        stream.Position = 0;
        using var reader = ComicArchiveReader.Open(stream, leaveOpen: true);
        using var cache = ComicFontCache.FromReader(reader);
        var typeface = cache.Resolve(fontId);
        Assert.Equal(family, typeface.FamilyName);
        using var skFont = new SKFont(typeface, 24);
        Assert.True(skFont.ContainsGlyphs("È già qui: àèéìòù!"));
        using var bitmap = new SKBitmap(400, 80);
        using var canvas = new SKCanvas(bitmap);
        canvas.Clear(SKColors.White);
        using var ink = new SKPaint { Color = SKColors.Black, IsAntialias = true };
        canvas.DrawText("È già qui: àèéìòù!", 10, 50, SKTextAlign.Left, skFont, ink);
        Assert.Contains(bitmap.Pixels, pixel => pixel.Red < 128);

        var reopened = reader.ToPackage();
        Assert.Equal(licenseBytes, reopened.Fonts[licensePath]);
        Assert.Equal(package.Fonts[font.File!], reopened.Fonts[font.File!]);
        using var savedAgain = new MemoryStream();
        ComicArchiveWriter.Save(reopened, savedAgain);
        savedAgain.Position = 0;
        using var secondReader = ComicArchiveReader.Open(savedAgain, leaveOpen: true);
        Assert.Equal(licenseBytes, secondReader.ToPackage().Fonts[licensePath]);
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
