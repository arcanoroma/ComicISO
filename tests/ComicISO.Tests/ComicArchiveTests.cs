using System.IO.Compression;
using ComicISO.Format;
using ComicISO.Format.Models;

namespace ComicISO.Tests;

public class ComicArchiveTests
{
    [Fact]
    public void RoundTrip_MultilingualComic_PreservesAllDataAndRichText()
    {
        var package = CreateSamplePackage();

        using var ms = new MemoryStream();
        ComicArchiveWriter.Save(package, ms);
        ms.Position = 0;

        using var reader = ComicArchiveReader.Open(ms, leaveOpen: true);

        // Manifest
        Assert.Equal("1.0", reader.Manifest.Version);
        Assert.Equal("Demo Comic", reader.Manifest.Metadata.Title);
        Assert.Equal(ReadingDirection.Ltr, reader.Manifest.Metadata.ReadingDirection);
        Assert.Equal(2, reader.Manifest.Languages.Count);
        Assert.Single(reader.Manifest.Fonts);
        Assert.Single(reader.Manifest.Pages);

        // Layout
        Assert.Equal(2, reader.Layout.Styles.Count);
        var pageLayout = Assert.Single(reader.Layout.Pages);
        Assert.Equal("p001", pageLayout.PageId);
        Assert.Equal(2, pageLayout.Regions.Count);

        var speechRegion = pageLayout.Regions[0];
        var poly = Assert.IsType<PolygonShape>(speechRegion.Shape);
        Assert.Equal(4, poly.Points.Count);
        Assert.Equal(new Point2D(100, 120), poly.Points[0]);

        var sfxRegion = pageLayout.Regions[1];
        Assert.Equal(-15.5, sfxRegion.Rotation);
        Assert.IsType<RectShape>(sfxRegion.Shape);

        // Locales (Italian & English)
        var itLocale = reader.ReadLocale("it");
        Assert.Equal("it", itLocale.Language);
        Assert.Equal("Ciao! <b>Attento</b> là fuori!", itLocale.Entries[0].Content);
        Assert.Equal("SBAM!", itLocale.Entries[1].Content);
        Assert.Equal(68, itLocale.Entries[1].FontSize);

        var enLocale = reader.ReadLocale("en");
        Assert.Equal("en", enLocale.Language);
        Assert.Equal("Hey! <b>Watch out</b> there!", enLocale.Entries[0].Content);
        Assert.Equal("BOOM!", enLocale.Entries[1].Content);

        // Binary assets (page image + font)
        Assert.Equal(new byte[] { 0x52, 0x49, 0x46, 0x46 }, reader.ReadPageBytes("p001"));
        Assert.Equal(new byte[] { 0x00, 0x01, 0x00, 0x00 }, reader.ReadFontBytes("dialogue"));
    }

    [Fact]
    public void Archive_WritesMimetypeFirstAndCompressesXmlEntries()
    {
        var package = CreateSamplePackage();

        using var ms = new MemoryStream();
        ComicArchiveWriter.Save(package, ms);
        ms.Position = 0;

        using var zip = new ZipArchive(ms, ZipArchiveMode.Read, leaveOpen: true);

        Assert.Equal(ComicConstants.MimeTypeEntry, zip.Entries[0].FullName);
        Assert.Equal(zip.Entries[0].Length, zip.Entries[0].CompressedLength);

        var manifestEntry = zip.GetEntry(ComicConstants.ManifestEntry);
        Assert.NotNull(manifestEntry);
        Assert.True(manifestEntry.CompressedLength < manifestEntry.Length);
    }

    private static ComicPackage CreateSamplePackage()
    {
        var package = new ComicPackage
        {
            Manifest = new ComicManifest
            {
                Metadata = new ComicMetadata
                {
                    Title = "Demo Comic",
                    Series = "ComicISO Samples",
                    Issue = "1",
                    Year = 2026,
                    DefaultLanguage = "it",
                    ReadingDirection = ReadingDirection.Ltr,
                    CoverPage = "p001",
                    Authors = [new ComicAuthor { Role = "writer", Name = "Aurora" }]
                },
                Languages =
                [
                    new LanguageEntry { Code = "it", Name = "Italiano", File = "locales/it.xml" },
                    new LanguageEntry { Code = "en", Name = "English", File = "locales/en.xml" }
                ],
                Fonts =
                [
                    new FontEntry { Id = "dialogue", Family = "Komika Axis", File = "fonts/komika.ttf" }
                ],
                Pages =
                [
                    new PageEntry { Id = "p001", File = "pages/001.webp", Width = 1600, Height = 2400 }
                ]
            },
            Layout = new ComicLayout
            {
                Styles =
                [
                    new TextStyle { Id = "dialogue", FontId = "dialogue", FontSize = 34, Uppercase = true },
                    new TextStyle { Id = "sfx", FontId = "dialogue", FontSize = 72, Color = "#FF2200", StrokeColor = "#FFFFFF", StrokeWidth = 6 }
                ],
                Pages =
                [
                    new PageLayout
                    {
                        PageId = "p001",
                        Regions =
                        [
                            new TextRegion
                            {
                                Id = "p001-r01",
                                Type = RegionType.Speech,
                                StyleId = "dialogue",
                                ZIndex = 1,
                                Shape = new PolygonShape([new(100, 120), new(400, 120), new(420, 280), new(90, 270)]),
                                Padding = new RegionPadding(10, 12, 10, 12)
                            },
                            new TextRegion
                            {
                                Id = "p001-r02",
                                Type = RegionType.Sfx,
                                StyleId = "sfx",
                                ZIndex = 2,
                                Rotation = -15.5,
                                AutoFit = false,
                                Shape = new RectShape(800, 1000, 450, 180)
                            }
                        ]
                    }
                ]
            }
        };

        package.Locales["it"] = new ComicLocale
        {
            Language = "it",
            Metadata = new LocaleMetadata { Title = "Fumetto Demo", Translator = "Aurora" },
            Entries =
            [
                new LocaleEntry { RegionId = "p001-r01", Content = "Ciao! <b>Attento</b> là fuori!" },
                new LocaleEntry { RegionId = "p001-r02", Content = "SBAM!", FontSize = 68 }
            ]
        };

        package.Locales["en"] = new ComicLocale
        {
            Language = "en",
            Metadata = new LocaleMetadata { Title = "Demo Comic", Translator = "Aurora" },
            Entries =
            [
                new LocaleEntry { RegionId = "p001-r01", Content = "Hey! <b>Watch out</b> there!" },
                new LocaleEntry { RegionId = "p001-r02", Content = "BOOM!" }
            ]
        };

        package.Pages["pages/001.webp"] = [0x52, 0x49, 0x46, 0x46];
        package.Fonts["fonts/komika.ttf"] = [0x00, 0x01, 0x00, 0x00];

        return package;
    }
}
