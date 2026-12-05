using ComicISO.Editor;
using ComicISO.Format;
using ComicISO.Format.Models;
using ComicISO.Rendering;
using SkiaSharp;

namespace ComicISO.Tests;

public class OriginalTextLayerTests
{
    [Theory]
    [InlineData(250, 230, 180)]
    [InlineData(255, 255, 255)]
    [InlineData(20, 35, 60)]
    public void FillSampler_FindsTheInteriorColorIncludingDarkBalloons(byte red, byte green, byte blue)
    {
        var fill = new SKColor(red, green, blue);
        using var bitmap = CreateArtwork(fill);
        Assert.Equal(fill, RegionFillSampler.SampleDominantColor(bitmap, new RectShape(20, 30, 90, 90)));
        Assert.Equal(fill, RegionFillSampler.SampleDominantColor(bitmap, new RectShape(10, 15, 45, 45), 120, 80));
    }

    [Fact]
    public void PreparingARegion_CreatesATranscriptionWithoutChangingOriginalImageBytes()
    {
        var package = CreatePackage();
        var original = package.Pages["pages/001.png"].ToArray();
        var region = package.Layout.Pages[0].Regions[0];
        package.Locales["it"].Entries.Clear();

        OriginalTextLayers.PrepareRegion(package, package.Manifest.Pages[0], region, original);

        Assert.Equal("it", region.OriginalLanguage);
        Assert.Equal("#FAE6B4", region.Background!.Color);
        Assert.Contains(package.Locales["it"].Entries, entry => entry.RegionId == region.Id);
        Assert.Equal(original, package.Pages["pages/001.png"]);
    }

    [Fact]
    public void CorrectingOriginalTranscription_DoesNotChangeAnyRenderedPixel()
    {
        var package = CreatePackage();
        package.Locales["it"].Entries[0].Content = "A corrected transcription, completely different from the printed lettering.";
        using var original = Render(package, "it", new RenderOptions { HideText = true });
        using var corrected = Render(package, "IT");
        Assert.Equal(original.Pixels, corrected.Pixels);
    }

    [Fact]
    public void Translation_IsComposedInMemoryAndSwitchingBackRestoresTheOriginal()
    {
        var package = CreatePackage();
        var bytes = package.Pages["pages/001.png"].ToArray();
        using var original = Render(package, "it");
        using var translated = Render(package, "en");
        using var restored = Render(package, "it");

        Assert.NotEqual(original.GetPixel(35, 50), translated.GetPixel(35, 50));
        Assert.Equal(new SKColor(250, 230, 180), translated.GetPixel(35, 50));
        Assert.Equal(original.GetPixel(5, 5), translated.GetPixel(5, 5));
        Assert.Equal(original.Pixels, restored.Pixels);
        Assert.Equal(bytes, package.Pages["pages/001.png"]);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void MissingOrEmptyTranslation_LeavesOriginalLetteringVisible(bool emptyEntry)
    {
        var package = CreatePackage();
        if (emptyEntry)
            package.Locales["es"].Entries.Add(new LocaleEntry { RegionId = "r1", Content = "  " });
        using var original = Render(package, "it");
        using var missing = Render(package, "es");
        Assert.Equal(original.Pixels, missing.Pixels);
    }

    [Fact]
    public void MixedLanguagePreview_FillsOnlyTheTranslatedRegion()
    {
        var package = CreatePackage();
        using var original = Render(package, "it");
        using var mixed = Render(package, "it", new RenderOptions
        {
            ResolveLanguageCode = id => id == "r1" ? "en" : "it",
            ResolveLocaleEntry = id => package.Locales[id == "r1" ? "en" : "it"].Entries.Single(entry => entry.RegionId == id)
        });
        Assert.Equal(new SKColor(250, 230, 180), mixed.GetPixel(35, 50));
        for (var y = 30; y < 120; y++)
            for (var x = 130; x < 220; x++)
                Assert.Equal(original.GetPixel(x, y), mixed.GetPixel(x, y));
    }

    [Fact]
    public void SavedArchive_ContainsOriginalBytesAndPreparedTranslationsRatherThanFlattenedImages()
    {
        var package = CreatePackage();
        var bytes = package.Pages["pages/001.png"].ToArray();
        using var preview = Render(package, "en");
        using var stream = Save(package);
        using var reader = ComicArchiveReader.Open(stream, leaveOpen: true);

        Assert.Equal(bytes, reader.ReadPageBytes("p1"));
        Assert.Equal("it", reader.Layout.Pages[0].Regions[0].OriginalLanguage);
        Assert.Equal("#FAE6B4", reader.Layout.Pages[0].Regions[0].Background!.Color);
        Assert.Equal("Hello", reader.ReadLocale("en").Entries[0].Content);
        var renderer = new ComicPageRenderer();
        using var original = renderer.RenderPageToBitmap(reader, "p1", "it");
        using var translated = renderer.RenderPageToBitmap(reader, "p1", "en");
        Assert.Equal(SKColors.Black, original.GetPixel(35, 50));
        Assert.Equal(new SKColor(250, 230, 180), translated.GetPixel(35, 50));
    }

    [Fact]
    public void DarkTranslationFill_UsesLegibleWhiteLettering()
    {
        var package = CreatePackage();
        using var dark = CreateArtwork(new SKColor(20, 35, 60));
        package.Pages["pages/001.png"] = Encode(dark);
        foreach (var region in package.Layout.Pages[0].Regions)
            OriginalTextLayers.PrepareRegion(package, package.Manifest.Pages[0], region, package.Pages["pages/001.png"]);
        using var translated = Render(package, "en");
        Assert.Contains(translated.Pixels, pixel => pixel.Red > 220 && pixel.Green > 220 && pixel.Blue > 220);
    }

    [Fact]
    public void TranslationOffsets_DoNotMoveTheContourFillAwayFromOriginalLettering()
    {
        var package = CreatePackage();
        package.Locales["en"].Entries[0].OffsetX = 25;
        using var translated = Render(package, "en");
        Assert.Equal(new SKColor(250, 230, 180), translated.GetPixel(35, 50));
        Assert.Equal(SKColors.CornflowerBlue, translated.GetPixel(120, 35));
    }

    [Fact]
    public void LegacyCleanArtwork_StillRendersItsOriginalLanguageDynamically()
    {
        var package = CreatePackage();
        foreach (var region in package.Layout.Pages[0].Regions)
            region.OriginalLanguage = null;
        using var artwork = Render(package, "it", new RenderOptions { HideText = true });
        using var rendered = Render(package, "it");
        Assert.False(artwork.Pixels.SequenceEqual(rendered.Pixels));
    }

    [Fact]
    public void LegacyPendingSession_RestoresSavedOriginalArtworkAndKeepsTranscriptions()
    {
        var package = CreatePackage();
        var original = package.Pages["pages/001.png"].ToArray();
        foreach (var region in package.Layout.Pages[0].Regions)
            region.OriginalLanguage = null;
        using var cleaned = CreateArtwork(SKColors.White);
        package.Pages["pages/001.png"] = Encode(cleaned);

        OriginalTextLayers.RestoreLegacySession(package, new Dictionary<string, byte[]> { ["pages/001.png"] = original }, ["r1"]);

        Assert.Equal(original, package.Pages["pages/001.png"]);
        Assert.All(package.Layout.Pages[0].Regions, region => Assert.Equal("it", region.OriginalLanguage));
        Assert.Equal("Original transcription", package.Locales["it"].Entries[0].Content);
        using var rendered = Render(package, "it");
        Assert.Equal(SKColors.Black, rendered.GetPixel(35, 50));
    }

    [Fact]
    public void MissingLegacyOriginal_DoesNotInventOrReplaceSourceArtwork()
    {
        var package = CreatePackage();
        foreach (var region in package.Layout.Pages[0].Regions)
            region.OriginalLanguage = null;
        var current = package.Pages["pages/001.png"].ToArray();
        OriginalTextLayers.RestoreLegacySession(package, new Dictionary<string, byte[]> { ["pages/001.png"] = current }, ["r1"]);
        Assert.All(package.Layout.Pages[0].Regions, region => Assert.Null(region.OriginalLanguage));
        Assert.Equal(current, package.Pages["pages/001.png"]);
    }

    private static ComicPackage CreatePackage()
    {
        using var artwork = CreateArtwork(new SKColor(250, 230, 180));
        var package = new ComicPackage();
        package.Manifest.Metadata.DefaultLanguage = "it";
        var page = new PageEntry { Id = "p1", File = "pages/001.png", Width = 240, Height = 160 };
        package.Manifest.Pages.Add(page);
        package.Pages[page.File] = Encode(artwork);
        foreach (var language in new[] { "it", "en", "es" })
        {
            package.Manifest.Languages.Add(new LanguageEntry { Code = language, Name = language, File = $"locales/{language}.xml" });
            package.Locales[language] = new ComicLocale { Language = language };
        }
        package.Layout.Styles.Add(new TextStyle { Id = "dialogue", FontSize = 18 });
        var layout = new PageLayout { PageId = page.Id };
        package.Layout.Pages.Add(layout);
        for (var index = 0; index < 2; index++)
        {
            var region = new TextRegion { Id = $"r{index + 1}", StyleId = "dialogue", AutoFit = false, Shape = new RectShape(20 + index * 110, 30, 90, 90) };
            layout.Regions.Add(region);
            OriginalTextLayers.PrepareRegion(package, page, region, package.Pages[page.File]);
            package.Locales["it"].Entries[index].Content = "Original transcription";
            package.Locales["en"].Entries.Add(new LocaleEntry { RegionId = region.Id, Content = "Hello" });
        }
        return package;
    }

    private static SKBitmap CreateArtwork(SKColor fill)
    {
        var bitmap = new SKBitmap(240, 160, SKColorType.Rgba8888, SKAlphaType.Premul);
        using var canvas = new SKCanvas(bitmap);
        canvas.Clear(SKColors.CornflowerBlue);
        using var background = new SKPaint { Color = fill };
        using var ink = new SKPaint { Color = SKColors.Black };
        foreach (var x in new[] { 20, 130 })
        {
            canvas.DrawRect(x, 30, 90, 90, background);
            canvas.DrawRect(x + 10, 45, 15, 35, ink);
        }
        return bitmap;
    }

    private static byte[] Encode(SKBitmap bitmap)
    {
        using var image = SKImage.FromBitmap(bitmap);
        using var data = image.Encode(SKEncodedImageFormat.Png, 100);
        return data.ToArray();
    }

    private static MemoryStream Save(ComicPackage package)
    {
        var stream = new MemoryStream();
        ComicArchiveWriter.Save(package, stream);
        stream.Position = 0;
        return stream;
    }

    private static SKBitmap Render(ComicPackage package, string language, RenderOptions? options = null)
    {
        using var stream = Save(package);
        using var reader = ComicArchiveReader.Open(stream, leaveOpen: true);
        return new ComicPageRenderer().RenderPageToBitmap(reader, "p1", language, options: options);
    }
}
