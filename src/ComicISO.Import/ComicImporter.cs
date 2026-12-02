using ComicISO.Format;
using ComicISO.Format.Models;
using SharpCompress.Archives;
using SkiaSharp;

namespace ComicISO.Import;

public sealed record ImportedPageData(
    int PageNumber,
    string PageId,
    string ArchivePath,
    int Width,
    int Height,
    byte[] WebpBytes,
    byte[] ThumbnailPng);

public sealed record ImportProgress(
    int CurrentPage,
    int TotalPages,
    string Message,
    byte[]? ThumbnailPng = null,
    ImportedPageData? Page = null);

public sealed class ImportOptions
{
    public string DefaultLanguageCode { get; set; } = "it";
    public string DefaultLanguageName { get; set; } = "Italiano";
    public int WebpQuality { get; set; } = 90;
    public int PdfTargetWidth { get; set; } = 1600;
    public ReadingDirection ReadingDirection { get; set; } = ReadingDirection.Ltr;
}

/// <summary>
/// Imports existing comics (.cbz, .cbr, .cb7, .cbt, .pdf, image folders, or image files)
/// into an editable <see cref="ComicPackage"/> ready for bubble cleaning and localization.
/// </summary>
public static class ComicImporter
{
    private static readonly HashSet<string> SupportedImageExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".png", ".jpg", ".jpeg", ".webp", ".bmp", ".gif"
    };

    private static readonly HashSet<string> SupportedArchiveExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".cbz", ".zip", ".cbr", ".rar", ".cb7", ".7z", ".cbt", ".tar"
    };

    public static ComicPackage ImportFromPath(
        string path,
        ImportOptions? options = null,
        IProgress<ImportProgress>? progress = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        options ??= new ImportOptions();

        if (Directory.Exists(path))
        {
            var imageFiles = Directory.EnumerateFiles(path)
                .Where(f => SupportedImageExtensions.Contains(Path.GetExtension(f)))
                .OrderBy(Path.GetFileName, NaturalSortComparer.Instance)
                .ToList();

            var title = new DirectoryInfo(path).Name;
            return ImportFromImageFiles(imageFiles, title, options, progress);
        }

        if (!File.Exists(path))
            throw new FileNotFoundException($"Source not found: {path}", path);

        var ext = Path.GetExtension(path);
        var baseTitle = Path.GetFileNameWithoutExtension(path);

        if (SupportedArchiveExtensions.Contains(ext))
            return ImportFromArchive(path, baseTitle, options, progress);

        if (ext.Equals(".pdf", StringComparison.OrdinalIgnoreCase))
            return ImportFromPdf(path, baseTitle, options, progress);

        if (SupportedImageExtensions.Contains(ext))
            return ImportFromImageFiles([path], baseTitle, options, progress);

        throw new NotSupportedException($"Unsupported import format '{ext}'. Supported: CBZ, CBR, CB7, CBT, PDF, and image files.");
    }

    public static ComicPackage ImportFromImageFiles(
        IEnumerable<string> imagePaths,
        string title,
        ImportOptions? options = null,
        IProgress<ImportProgress>? progress = null)
    {
        options ??= new ImportOptions();
        var sorted = imagePaths
            .Where(File.Exists)
            .OrderBy(Path.GetFileName, NaturalSortComparer.Instance)
            .ToList();

        progress?.Report(new ImportProgress(0, sorted.Count, $"Reading {sorted.Count} image(s)..."));
        var rawPages = new List<byte[]>(sorted.Count);
        foreach (var file in sorted)
            rawPages.Add(File.ReadAllBytes(file));

        return BuildPackageFromRawPages(rawPages, title, options, progress);
    }

    public static ComicPackage ImportFromArchive(
        string archivePath,
        string title,
        ImportOptions? options = null,
        IProgress<ImportProgress>? progress = null)
    {
        options ??= new ImportOptions();

        progress?.Report(new ImportProgress(0, 0, "Opening archive..."));
        using var archive = ArchiveFactory.OpenArchive(archivePath);
        var imageEntries = archive.Entries
            .Where(e => !e.IsDirectory && !string.IsNullOrWhiteSpace(e.Key) &&
                        !e.Key.Contains("__MACOSX", StringComparison.OrdinalIgnoreCase) &&
                        SupportedImageExtensions.Contains(Path.GetExtension(e.Key)))
            .OrderBy(e => e.Key, NaturalSortComparer.Instance)
            .ToList();

        var total = imageEntries.Count;
        var package = CreatePackageShell(title, options);
        var pageNum = 0;

        for (var i = 0; i < total; i++)
        {
            progress?.Report(new ImportProgress(i, total, $"Importing page {i + 1} / {total}..."));
            using var stream = imageEntries[i].OpenEntryStream();
            using var ms = new MemoryStream();
            stream.CopyTo(ms);

            using var data = SKData.CreateCopy(ms.ToArray());
            using var img = SKImage.FromEncodedData(data);
            if (img is null)
                continue;

            using var encoded = img.Encode(SKEncodedImageFormat.Webp, Math.Clamp(options.WebpQuality, 1, 100));
            var webpBytes = encoded.ToArray();
            pageNum++;
            var pageId = $"p{pageNum:D3}";
            var entryArchivePath = $"pages/{pageNum:D3}.webp";
            AddPageToPackage(package, pageNum, img.Width, img.Height, webpBytes);

            if (progress is not null)
            {
                var thumb = CreateThumbnailPng(img);
                var pageData = new ImportedPageData(pageNum, pageId, entryArchivePath, img.Width, img.Height, webpBytes, thumb);
                progress.Report(new ImportProgress(i + 1, total, $"Importing page {i + 1} / {total}...", thumb, pageData));
            }
        }

        if (package.Manifest.Pages.Count > 0)
        {
            package.Manifest.Metadata.CoverPage = package.Manifest.Pages[0].Id;
            ScaleDefaultStylesToPageHeight(package);
        }

        return package;
    }

    public static ComicPackage ImportFromPdf(
        string pdfPath,
        string title,
        ImportOptions? options = null,
        IProgress<ImportProgress>? progress = null)
    {
        options ??= new ImportOptions();
        var webpPages = PdfPageImporter.RenderPdfPagesToWebp(
            pdfPath,
            options.PdfTargetWidth,
            options.WebpQuality,
            progress);

        var package = CreatePackageShell(title, options);
        var pageNum = 0;

        foreach (var webpBytes in webpPages)
        {
            using var data = SKData.CreateCopy(webpBytes);
            using var img = SKImage.FromEncodedData(data);
            if (img is null)
                continue;

            pageNum++;
            AddPageToPackage(package, pageNum, img.Width, img.Height, webpBytes);
        }

        if (package.Manifest.Pages.Count > 0)
        {
            package.Manifest.Metadata.CoverPage = package.Manifest.Pages[0].Id;
            ScaleDefaultStylesToPageHeight(package);
        }

        return package;
    }

    private static ComicPackage BuildPackageFromRawPages(
        IReadOnlyList<byte[]> rawImages,
        string title,
        ImportOptions options,
        IProgress<ImportProgress>? progress = null)
    {
        var package = CreatePackageShell(title, options);
        var pageNum = 0;

        for (var i = 0; i < rawImages.Count; i++)
        {
            using var data = SKData.CreateCopy(rawImages[i]);
            using var img = SKImage.FromEncodedData(data);
            if (img is null)
                continue;

            using var encoded = img.Encode(SKEncodedImageFormat.Webp, Math.Clamp(options.WebpQuality, 1, 100));
            var webpBytes = encoded.ToArray();
            pageNum++;
            var pageId = $"p{pageNum:D3}";
            var entryArchivePath = $"pages/{pageNum:D3}.webp";
            AddPageToPackage(package, pageNum, img.Width, img.Height, webpBytes);

            if (progress is not null)
            {
                var thumb = CreateThumbnailPng(img);
                var pageData = new ImportedPageData(pageNum, pageId, entryArchivePath, img.Width, img.Height, webpBytes, thumb);
                progress.Report(new ImportProgress(i + 1, rawImages.Count, $"Encoding page {i + 1} / {rawImages.Count}...", thumb, pageData));
            }
        }

        if (package.Manifest.Pages.Count > 0)
        {
            package.Manifest.Metadata.CoverPage = package.Manifest.Pages[0].Id;
            ScaleDefaultStylesToPageHeight(package);
        }

        return package;
    }

    internal static byte[] CreateThumbnailPng(SKImage source, int maxHeight = 96)
    {
        var scale = Math.Min(1.0, (double)maxHeight / Math.Max(1, source.Height));
        var w = Math.Max(1, (int)Math.Round(source.Width * scale));
        var h = Math.Max(1, (int)Math.Round(source.Height * scale));

        using var surface = SKSurface.Create(new SKImageInfo(w, h, SKColorType.Rgba8888, SKAlphaType.Opaque));
        surface.Canvas.Clear(SKColors.White);
        surface.Canvas.DrawImage(source, new SKRect(0, 0, w, h), new SKSamplingOptions(SKFilterMode.Linear, SKMipmapMode.None));
        using var snap = surface.Snapshot();
        using var png = snap.Encode(SKEncodedImageFormat.Png, 85);
        return png.ToArray();
    }

    private static void ScaleDefaultStylesToPageHeight(ComicPackage package)
    {
        var avgHeight = package.Manifest.Pages.Average(p => (double)p.Height);
        if (avgHeight <= 0)
            return;

        var scale = Math.Clamp(avgHeight / 1400.0, 0.75, 4.0);
        foreach (var style in package.Layout.Styles)
        {
            style.FontSize = Math.Round(style.FontSize * scale);
            if (style.MinFontSize.HasValue)
                style.MinFontSize = Math.Round(style.MinFontSize.Value * scale);
            if (style.MaxFontSize.HasValue)
                style.MaxFontSize = Math.Round(style.MaxFontSize.Value * scale);
            if (style.StrokeWidth.HasValue)
                style.StrokeWidth = Math.Round(style.StrokeWidth.Value * scale, 1);
        }
    }

    private static ComicPackage CreatePackageShell(string title, ImportOptions options)
    {
        var package = new ComicPackage
        {
            Manifest = new ComicManifest
            {
                Metadata = new ComicMetadata
                {
                    Title = string.IsNullOrWhiteSpace(title) ? "Untitled Comic" : title,
                    DefaultLanguage = options.DefaultLanguageCode,
                    ReadingDirection = options.ReadingDirection,
                    Year = DateTime.UtcNow.Year
                },
                Languages =
                [
                    new LanguageEntry
                    {
                        Code = options.DefaultLanguageCode,
                        Name = options.DefaultLanguageName,
                        File = $"locales/{options.DefaultLanguageCode}.xml"
                    }
                ]
            },
            Layout = new ComicLayout
            {
                Styles =
                [
                    new TextStyle { Id = "dialogue", FontSize = 32, MinFontSize = 14, MaxFontSize = 44, Color = "#111111", Uppercase = true },
                    new TextStyle { Id = "caption", FontSize = 28, MinFontSize = 14, MaxFontSize = 36, Color = "#111111", Italic = true },
                    new TextStyle { Id = "sfx", FontSize = 72, Color = "#FF2200", StrokeColor = "#FFFFFF", StrokeWidth = 6, Bold = true, Uppercase = true }
                ]
            }
        };

        package.Locales[options.DefaultLanguageCode] = new ComicLocale
        {
            Language = options.DefaultLanguageCode,
            Metadata = new LocaleMetadata { Title = package.Manifest.Metadata.Title }
        };

        return package;
    }

    private static void AddPageToPackage(
        ComicPackage package,
        int pageNum,
        int width,
        int height,
        byte[] webpBytes)
    {
        var pageId = $"p{pageNum:D3}";
        var archivePath = $"pages/{pageNum:D3}.webp";

        package.Manifest.Pages.Add(new PageEntry
        {
            Id = pageId,
            File = archivePath,
            Width = width,
            Height = height
        });

        package.Layout.Pages.Add(new PageLayout { PageId = pageId });
        package.Pages[archivePath] = webpBytes;
    }
}
