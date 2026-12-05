using System.Globalization;
using ComicISO.Format;
using ComicISO.Format.Models;
using SkiaSharp;

namespace ComicISO.Demo;

/// <summary>
/// Loads the bundled sample comic without changing its original JPEG artwork.
/// Every call creates a fresh package so the demo can be edited and reset safely.
/// </summary>
public static class SampleComicBuilder
{
    private const string ResourcePrefix = "ComicISO.Demo.Pages.";

    public static ComicPackage BuildPackage()
    {
        var assembly = typeof(SampleComicBuilder).Assembly;
        var resources = assembly.GetManifestResourceNames()
            .Where(name => name.StartsWith(ResourcePrefix, StringComparison.Ordinal) &&
                           name.EndsWith(".jpg", StringComparison.OrdinalIgnoreCase))
            .OrderBy(name => int.Parse(name[ResourcePrefix.Length..^4], CultureInfo.InvariantCulture))
            .ToList();

        if (resources.Count == 0)
            throw new InvalidOperationException("The sample comic images were not embedded in ComicISO.Demo.");

        var package = new ComicPackage
        {
            Manifest = new ComicManifest
            {
                Metadata = new ComicMetadata
                {
                    Title = "Il segreto di Isla de la Muerte",
                    Series = "ComicISO Demo",
                    Issue = "1",
                    DefaultLanguage = "it",
                    ReadingDirection = ReadingDirection.Ltr,
                    CoverPage = "p001"
                },
                Languages =
                [
                    new LanguageEntry { Code = "it", Name = "Italiano", File = "locales/it.xml" }
                ]
            }
        };
        package.Locales["it"] = new ComicLocale
        {
            Language = "it",
            Metadata = new LocaleMetadata { Title = package.Manifest.Metadata.Title }
        };

        foreach (var resource in resources)
        {
            using var source = assembly.GetManifestResourceStream(resource)
                ?? throw new InvalidOperationException($"Could not load sample image '{resource}'.");
            using var buffer = new MemoryStream();
            source.CopyTo(buffer);
            var bytes = buffer.ToArray();

            using var data = SKData.CreateCopy(bytes);
            using var image = SKImage.FromEncodedData(data)
                ?? throw new InvalidDataException($"Could not decode sample image '{resource}'.");

            var number = package.Manifest.Pages.Count + 1;
            var pageId = $"p{number:D3}";
            var path = $"pages/{number:D3}.jpg";
            package.Manifest.Pages.Add(new PageEntry
            {
                Id = pageId,
                File = path,
                Width = image.Width,
                Height = image.Height
            });
            package.Pages[path] = bytes;

            // These source pages already contain Italian lettering. Regions and localized
            // text are created by the user with the Editor's OCR and cleaning tools.
            package.Layout.Pages.Add(new PageLayout { PageId = pageId });
        }

        return package;
    }
}
