using ComicISO.Demo;
using ComicISO.Format;
using ComicISO.Reader.Core;
using ComicISO.Rendering;

namespace ComicISO.Tests;

public class DemoComicTests
{
    [Fact]
    public void SampleComic_LoadsAllTwelveOriginalImagesInNumericOrder()
    {
        var package = SampleComicBuilder.BuildPackage();

        Assert.Equal(12, package.Manifest.Pages.Count);
        Assert.Equal("p001", package.Manifest.Metadata.CoverPage);
        Assert.Equal("it", package.Manifest.Metadata.DefaultLanguage);
        Assert.Empty(package.Locales["it"].Entries);
        Assert.All(package.Layout.Pages, page => Assert.Empty(page.Regions));

        for (var index = 0; index < 12; index++)
        {
            var number = index + 1;
            var page = package.Manifest.Pages[index];
            Assert.Equal($"p{number:D3}", page.Id);
            Assert.Equal($"pages/{number:D3}.jpg", page.File);
            Assert.True(page.Width > 0);
            Assert.True(page.Height > 0);

            using var original = typeof(SampleComicBuilder).Assembly
                .GetManifestResourceStream($"ComicISO.Demo.Pages.{number}.jpg");
            Assert.NotNull(original);
            using var expected = new MemoryStream();
            original.CopyTo(expected);
            Assert.Equal(expected.ToArray(), package.Pages[page.File]);
        }
    }

    [Fact]
    public void ReaderDemo_OpensAndRendersTheBundledComicWithoutDynamicText()
    {
        using var stream = DemoComicBuilder.BuildDemoStream();
        using var reader = ComicArchiveReader.Open(stream, leaveOpen: true);

        Assert.Equal("Il segreto di Isla de la Muerte", reader.Manifest.Metadata.Title);
        Assert.Equal(12, reader.Manifest.Pages.Count);
        Assert.Equal("it", Assert.Single(reader.Manifest.Languages).Code);
        Assert.Empty(reader.ReadLocale("it").Entries);

        var renderer = new ComicPageRenderer();
        foreach (var pageId in new[] { "p001", "p010", "p012" })
        {
            using var bitmap = renderer.RenderPageToBitmap(reader, pageId, "it", targetWidth: 216);
            Assert.Equal(216, bitmap.Width);
            Assert.True(bitmap.Height > bitmap.Width);
        }
    }

    [Fact]
    public void TextDemo_PreservesTheMultilingualDynamicTextExample()
    {
        using var stream = DemoComicBuilder.BuildTextDemoStream();
        using var reader = ComicArchiveReader.Open(stream, leaveOpen: true);

        Assert.Equal(2, reader.Manifest.Pages.Count);
        Assert.Equal(new[] { "it", "en", "es" }, reader.Manifest.Languages.Select(language => language.Code));
        Assert.NotEmpty(reader.Layout.Pages[0].Regions);
        foreach (var language in reader.Manifest.Languages)
            Assert.NotEmpty(reader.ReadLocale(language.Code).Entries);
    }
}
