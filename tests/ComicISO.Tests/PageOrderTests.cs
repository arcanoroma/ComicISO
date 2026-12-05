using ComicISO.Editor;
using ComicISO.Format;
using ComicISO.Format.Models;

namespace ComicISO.Tests;

public class PageOrderTests
{
    [Theory]
    [InlineData("p1", 4, "p2,p3,p4,p1", 3)]
    [InlineData("p4", 0, "p4,p1,p2,p3", 0)]
    [InlineData("p2", 3, "p1,p3,p2,p4", 2)]
    [InlineData("p3", 1, "p1,p3,p2,p4", 1)]
    [InlineData("p2", 1, "p1,p2,p3,p4", 1)]
    [InlineData("p2", 2, "p1,p2,p3,p4", 1)]
    public void MovePage_InsertsAtTheRequestedGap(string pageId, int gap, string expectedOrder, int expectedIndex)
    {
        var package = CreatePackage();
        var movedPage = package.Manifest.Pages.Single(page => page.Id == pageId);

        var index = EditorPageOrder.MovePage(package, pageId, gap);

        Assert.Equal(expectedIndex, index);
        Assert.Equal(expectedOrder.Split(','), package.Manifest.Pages.Select(page => page.Id));
        Assert.Same(movedPage, package.Manifest.Pages[index]);
    }

    [Fact]
    public void ReorderedComic_RoundTripsOrderAndPreservesArtworkContoursTranslationsAndCover()
    {
        var package = CreatePackage();
        EditorPageOrder.MovePage(package, "p1", 4);

        using var stream = new MemoryStream();
        ComicArchiveWriter.Save(package, stream);
        stream.Position = 0;
        using var reader = ComicArchiveReader.Open(stream, leaveOpen: true);

        Assert.Equal(new[] { "p2", "p3", "p4", "p1" }, reader.Manifest.Pages.Select(page => page.Id));
        Assert.Equal("p1", reader.Manifest.Metadata.CoverPage);
        foreach (var page in reader.Manifest.Pages)
        {
            Assert.Equal(package.Pages[page.File], reader.ReadPageBytes(page.Id));
            var region = Assert.Single(reader.Layout.Pages.Single(layout => layout.PageId == page.Id).Regions);
            Assert.Equal($"{page.Id}-bubble", region.Id);
            Assert.Equal($"Testo {page.Id}", reader.ReadLocale("it").Entries.Single(entry => entry.RegionId == region.Id).Content);
        }
    }

    [Fact]
    public void InvalidDrop_DoesNotChangeTheDocument()
    {
        var package = CreatePackage();
        Assert.Throws<ArgumentOutOfRangeException>(() => EditorPageOrder.MovePage(package, "p1", -1));
        Assert.Throws<ArgumentOutOfRangeException>(() => EditorPageOrder.MovePage(package, "p1", 5));
        Assert.Throws<KeyNotFoundException>(() => EditorPageOrder.MovePage(package, "missing", 0));
        Assert.Equal(new[] { "p1", "p2", "p3", "p4" }, package.Manifest.Pages.Select(page => page.Id));
    }

    private static ComicPackage CreatePackage()
    {
        var package = new ComicPackage();
        package.Manifest.Metadata.DefaultLanguage = "it";
        package.Manifest.Metadata.CoverPage = "p1";
        package.Manifest.Languages.Add(new LanguageEntry { Code = "it", Name = "Italiano", File = "locales/it.xml" });
        var locale = new ComicLocale { Language = "it" };
        package.Locales["it"] = locale;
        for (var number = 1; number <= 4; number++)
        {
            var id = $"p{number}";
            var path = $"pages/{number}.jpg";
            package.Manifest.Pages.Add(new PageEntry { Id = id, File = path, Width = 100, Height = 200 });
            package.Pages[path] = [(byte)number];
            package.Layout.Pages.Add(new PageLayout
            {
                PageId = id,
                Regions = [new TextRegion { Id = $"{id}-bubble", Shape = new RectShape(10, 20, 30, 40) }]
            });
            locale.Entries.Add(new LocaleEntry { RegionId = $"{id}-bubble", Content = $"Testo {id}" });
        }
        return package;
    }
}
