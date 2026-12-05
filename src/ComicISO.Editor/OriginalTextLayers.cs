using ComicISO.Format;
using ComicISO.Format.Models;
using ComicISO.Rendering;
using SkiaSharp;

namespace ComicISO.Editor;

/// <summary>Prepares reversible translation layers without changing original image bytes.</summary>
public static class OriginalTextLayers
{
    public static void PrepareRegion(ComicPackage package, PageEntry page, TextRegion region, byte[] originalArtwork)
    {
        region.OriginalLanguage = package.Manifest.Metadata.DefaultLanguage;
        ResampleBackground(page, region, originalArtwork);
        EnsureTranscription(package, region);
    }

    public static void ResampleBackground(PageEntry page, TextRegion region, byte[] originalArtwork)
    {
        using var bitmap = SKBitmap.Decode(originalArtwork)
            ?? throw new InvalidDataException("Could not decode original artwork.");
        SetBackground(page, region, bitmap);
    }

    private static void SetBackground(PageEntry page, TextRegion region, SKBitmap bitmap)
    {
        var color = RegionFillSampler.SampleDominantColor(bitmap, region.Shape, page.Width, page.Height);
        region.Background = new RegionBackground($"#{color.Red:X2}{color.Green:X2}{color.Blue:X2}", 1);
    }

    private static void EnsureTranscription(ComicPackage package, TextRegion region)
    {
        var language = region.OriginalLanguage!;
        if (!package.Locales.TryGetValue(language, out var locale))
        {
            locale = new ComicLocale { Language = language };
            package.Locales[language] = locale;
        }
        if (!locale.Entries.Any(entry => string.Equals(entry.RegionId, region.Id, StringComparison.OrdinalIgnoreCase)))
            locale.Entries.Add(new LocaleEntry { RegionId = region.Id });
    }

    /// <summary>Upgrades old pending work only when its saved untouched images are available.</summary>
    public static void RestoreLegacySession(ComicPackage package, IReadOnlyDictionary<string, byte[]> originals, IEnumerable<string> cleanedRegionIds)
    {
        var cleaned = cleanedRegionIds.ToHashSet(StringComparer.OrdinalIgnoreCase);
        foreach (var page in package.Manifest.Pages)
        {
            var layout = package.Layout.Pages.FirstOrDefault(layout => layout.PageId == page.Id);
            if (layout is null || !layout.Regions.Any(region => cleaned.Contains(region.Id)) ||
                !originals.TryGetValue(page.File, out var original) ||
                !package.Pages.TryGetValue(page.File, out var current) || original.AsSpan().SequenceEqual(current))
                continue;

            using var bitmap = SKBitmap.Decode(original)
                ?? throw new InvalidDataException("Could not decode saved original artwork.");
            package.Pages[page.File] = original.ToArray();
            foreach (var region in layout.Regions)
            {
                region.OriginalLanguage = package.Manifest.Metadata.DefaultLanguage;
                SetBackground(page, region, bitmap);
                EnsureTranscription(package, region);
            }
        }
    }
}
