using System.IO.Compression;
using System.Text;
using ComicISO.Format.Serialization;

namespace ComicISO.Format;

/// <summary>
/// Writes a <see cref="ComicPackage"/> to a ComicISO (.ciso) ZIP archive using
/// per-entry compression levels optimized for both size and random-access reading.
/// </summary>
public static class ComicArchiveWriter
{
    public static void Save(ComicPackage package, string filePath)
    {
        ArgumentNullException.ThrowIfNull(package);
        ArgumentException.ThrowIfNullOrWhiteSpace(filePath);

        using var fs = File.Create(filePath);
        Save(package, fs);
    }

    public static void Save(ComicPackage package, Stream destination)
    {
        ArgumentNullException.ThrowIfNull(package);
        ArgumentNullException.ThrowIfNull(destination);

        using var archive = new ZipArchive(destination, ZipArchiveMode.Create, leaveOpen: true);

        // 1. Uncompressed mimetype as the very first entry (EPUB-style magic identification)
        WriteBytesEntry(archive, ComicConstants.MimeTypeEntry,
            Encoding.ASCII.GetBytes(ComicConstants.MimeType), CompressionLevel.NoCompression);

        // 2. manifest.xml (Optimal compression)
        WriteXmlEntry(archive, ComicConstants.ManifestEntry,
            ComicXmlSerializer.SerializeManifest(package.Manifest));

        // 3. layout.xml (Optimal compression)
        WriteXmlEntry(archive, ComicConstants.LayoutEntry,
            ComicXmlSerializer.SerializeLayout(package.Layout));

        // 4. locales/*.xml (Optimal compression)
        foreach (var (langCode, locale) in package.Locales)
        {
            var entryPath = package.Manifest.Languages
                .FirstOrDefault(l => string.Equals(l.Code, langCode, StringComparison.OrdinalIgnoreCase))?.File
                ?? $"locales/{langCode}.xml";

            WriteXmlEntry(archive, NormalizeEntryPath(entryPath),
                ComicXmlSerializer.SerializeLocale(locale));
        }

        // 5. pages/* (Fastest for pre-compressed formats like WebP/AVIF/JPEG, Optimal for PNG/BMP)
        foreach (var (path, data) in package.Pages)
        {
            var normalized = NormalizeEntryPath(path);
            WriteBytesEntry(archive, normalized, data, GetCompressionLevelForPath(normalized));
        }

        // 6. fonts/* (Optimal for TTF/OTF, Fastest for WOFF2)
        foreach (var (path, data) in package.Fonts)
        {
            var normalized = NormalizeEntryPath(path);
            WriteBytesEntry(archive, normalized, data, GetCompressionLevelForPath(normalized));
        }
    }

    public static CompressionLevel GetCompressionLevelForPath(string entryPath)
    {
        var ext = Path.GetExtension(entryPath).ToLowerInvariant();
        return ext switch
        {
            ".webp" or ".avif" or ".jpg" or ".jpeg" or ".woff2" => CompressionLevel.Fastest,
            _ => CompressionLevel.Optimal
        };
    }

    private static void WriteXmlEntry(ZipArchive archive, string entryPath, System.Xml.Linq.XDocument doc)
    {
        var entry = archive.CreateEntry(entryPath, CompressionLevel.Optimal);
        using var stream = entry.Open();
        ComicXmlSerializer.WriteDocument(doc, stream);
    }

    private static void WriteBytesEntry(ZipArchive archive, string entryPath, byte[] data, CompressionLevel level)
    {
        var entry = archive.CreateEntry(entryPath, level);
        using var stream = entry.Open();
        stream.Write(data, 0, data.Length);
    }

    private static string NormalizeEntryPath(string path) =>
        path.Replace('\\', '/').TrimStart('/');
}
