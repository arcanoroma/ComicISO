using ComicISO.Format;
using ComicISO.Format.Models;
using ComicISO.Import;

namespace ComicISO.AI;

/// <summary>
/// Configuration options for <see cref="ComicAnalysisPipeline"/>.
/// </summary>
public sealed class ComicAnalysisOptions
{
    /// <summary>
    /// BCP-47 language code for the locale where OCR text entries will be stored.
    /// Defaults to the package's <see cref="ComicMetadata.DefaultLanguage"/> if null or empty.
    /// </summary>
    public string? TargetLanguage { get; set; }

    /// <summary>
    /// When true, cleans detected speech bubbles from the page artwork using the configured <see cref="IInpaintingProvider"/>.
    /// </summary>
    public bool CleanArtwork { get; set; } = true;

    /// <summary>
    /// When true, runs the configured <see cref="IOcrProvider"/> on each detected region before cleaning.
    /// </summary>
    public bool RunOcr { get; set; } = true;

    /// <summary>
    /// When true, replaces any existing regions on the analyzed page instead of appending.
    /// </summary>
    public bool ReplaceExistingRegions { get; set; }

    /// <summary>
    /// Optional default <see cref="TextStyle.Id"/> assigned to newly created <see cref="TextRegion"/> entries.
    /// </summary>
    public string? DefaultStyleId { get; set; }

    /// <summary>
    /// Optional default padding applied to newly created <see cref="TextRegion"/> entries.
    /// </summary>
    public RegionPadding? DefaultPadding { get; set; } = new(8, 12, 8, 12);
}

/// <summary>
/// Summary of automated analysis performed on a single comic page.
/// </summary>
public sealed record PageAnalysisResult(
    string PageId,
    int RegionsDetected,
    int RegionsCleaned,
    int TextsRecognized);

/// <summary>
/// Aggregated summary of automated analysis performed across an entire <see cref="ComicPackage"/>.
/// </summary>
public sealed record PackageAnalysisResult(
    IReadOnlyList<PageAnalysisResult> Pages,
    int TotalRegionsDetected,
    int TotalTextsRecognized);

/// <summary>
/// Orchestrates the Detect -> OCR -> Clean pipeline on a single page or an entire <see cref="ComicPackage"/>,
/// adding detected <see cref="TextRegion"/>s to <c>layout.xml</c>, cleaning artwork, and inserting
/// recognized dialogue into the target <see cref="ComicLocale"/>.
/// </summary>
public sealed class ComicAnalysisPipeline
{
    private readonly IBubbleDetector _detector;
    private readonly IInpaintingProvider _inpaintingProvider;
    private readonly IOcrProvider _ocrProvider;

    /// <summary>
    /// Creates a new analysis pipeline. Any omitted provider falls back to a working built-in default.
    /// </summary>
    public ComicAnalysisPipeline(
        IBubbleDetector? detector = null,
        IInpaintingProvider? inpaintingProvider = null,
        IOcrProvider? ocrProvider = null)
    {
        _detector = detector ?? new HeuristicBubbleDetector();
        _inpaintingProvider = inpaintingProvider ?? new SmartFillBubbleCleaner();
        _ocrProvider = ocrProvider ?? new TesseractOcrProvider();
    }

    /// <summary>
    /// Runs bubble detection, OCR, and artwork cleaning on a single page of <paramref name="package"/>.
    /// </summary>
    public PageAnalysisResult AnalyzePage(
        ComicPackage package,
        string pageId,
        ComicAnalysisOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(package);
        ArgumentException.ThrowIfNullOrWhiteSpace(pageId);

        options ??= new ComicAnalysisOptions();

        var pageEntry = package.Manifest.Pages.FirstOrDefault(
            p => string.Equals(p.Id, pageId, StringComparison.OrdinalIgnoreCase))
            ?? throw new KeyNotFoundException($"Page '{pageId}' was not found in the comic manifest.");

        if (!package.Pages.TryGetValue(pageEntry.File, out var originalBytes) || originalBytes.Length == 0)
            return new PageAnalysisResult(pageEntry.Id, 0, 0, 0);

        var targetLanguage = string.IsNullOrWhiteSpace(options.TargetLanguage)
            ? (string.IsNullOrWhiteSpace(package.Manifest.Metadata.DefaultLanguage)
                ? "en"
                : package.Manifest.Metadata.DefaultLanguage)
            : options.TargetLanguage;

        var detected = _detector.DetectBubbles(originalBytes);
        if (detected.Count == 0)
            return new PageAnalysisResult(pageEntry.Id, 0, 0, 0);

        var pageLayout = GetOrCreatePageLayout(package.Layout, pageEntry.Id);
        var locale = GetOrCreateLocale(package, targetLanguage);

        if (options.ReplaceExistingRegions && pageLayout.Regions.Count > 0)
        {
            var removedIds = new HashSet<string>(
                pageLayout.Regions.Select(r => r.Id),
                StringComparer.OrdinalIgnoreCase);
            pageLayout.Regions.Clear();
            locale.Entries.RemoveAll(e => removedIds.Contains(e.RegionId));
        }

        var existingIds = new HashSet<string>(
            pageLayout.Regions.Select(r => r.Id),
            StringComparer.OrdinalIgnoreCase);

        var workingBytes = originalBytes;
        var regionsCleaned = 0;
        var textsRecognized = 0;
        var nextIndex = pageLayout.Regions.Count + 1;

        foreach (var bubble in detected)
        {
            string regionId;
            do
            {
                regionId = $"{pageEntry.Id}_r{nextIndex:D2}";
                nextIndex++;
            }
            while (!existingIds.Add(regionId));

            var region = new TextRegion
            {
                Id = regionId,
                Type = bubble.SuggestedType,
                StyleId = options.DefaultStyleId,
                AutoFit = true,
                Shape = bubble.Shape,
                Padding = options.DefaultPadding
            };

            pageLayout.Regions.Add(region);

            // Run OCR on the original (uncleaned) page bytes so the dialogue ink is still intact.
            var text = options.RunOcr
                ? _ocrProvider.RecognizeText(originalBytes, bubble.Shape, targetLanguage)
                : string.Empty;

            if (!string.IsNullOrWhiteSpace(text))
                textsRecognized++;

            UpsertLocaleEntry(locale, regionId, text);

            if (options.CleanArtwork)
            {
                workingBytes = _inpaintingProvider.CleanRegion(workingBytes, bubble.Shape);
                regionsCleaned++;
            }
        }

        if (options.CleanArtwork && regionsCleaned > 0)
            package.Pages[pageEntry.File] = workingBytes;

        return new PageAnalysisResult(pageEntry.Id, detected.Count, regionsCleaned, textsRecognized);
    }

    /// <summary>
    /// Runs bubble detection, OCR, and artwork cleaning across every page in <paramref name="package"/>.
    /// </summary>
    public PackageAnalysisResult AnalyzePackage(
        ComicPackage package,
        ComicAnalysisOptions? options = null,
        IProgress<PageAnalysisResult>? progress = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(package);
        options ??= new ComicAnalysisOptions();

        var pageResults = new List<PageAnalysisResult>(package.Manifest.Pages.Count);
        var totalRegions = 0;
        var totalTexts = 0;

        foreach (var page in package.Manifest.Pages)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var result = AnalyzePage(package, page.Id, options);
            pageResults.Add(result);
            totalRegions += result.RegionsDetected;
            totalTexts += result.TextsRecognized;
            progress?.Report(result);
        }

        return new PackageAnalysisResult(pageResults, totalRegions, totalTexts);
    }

    private static PageLayout GetOrCreatePageLayout(ComicLayout layout, string pageId)
    {
        var existing = layout.Pages.FirstOrDefault(
            p => string.Equals(p.PageId, pageId, StringComparison.OrdinalIgnoreCase));

        if (existing is not null)
            return existing;

        var created = new PageLayout { PageId = pageId };
        layout.Pages.Add(created);
        return created;
    }

    private static ComicLocale GetOrCreateLocale(ComicPackage package, string languageCode)
    {
        if (!package.Locales.TryGetValue(languageCode, out var locale))
        {
            locale = new ComicLocale { Language = languageCode };
            package.Locales[languageCode] = locale;
        }

        var hasManifestEntry = package.Manifest.Languages.Any(
            l => string.Equals(l.Code, languageCode, StringComparison.OrdinalIgnoreCase));

        if (!hasManifestEntry)
        {
            package.Manifest.Languages.Add(new LanguageEntry
            {
                Code = languageCode,
                Name = languageCode,
                File = $"locales/{languageCode}.xml"
            });
        }

        return locale;
    }

    private static void UpsertLocaleEntry(ComicLocale locale, string regionId, string content)
    {
        var existing = locale.Entries.FirstOrDefault(
            e => string.Equals(e.RegionId, regionId, StringComparison.OrdinalIgnoreCase));

        if (existing is not null)
        {
            existing.Content = content;
        }
        else
        {
            locale.Entries.Add(new LocaleEntry
            {
                RegionId = regionId,
                Content = content
            });
        }
    }
}
