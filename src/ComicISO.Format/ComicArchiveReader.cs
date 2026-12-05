using System.IO.Compression;
using System.Text;
using ComicISO.Format.Models;
using ComicISO.Format.Serialization;

namespace ComicISO.Format;

/// <summary>
/// Random-access reader for ComicISO (.ciso) archives.
/// Streams individual pages, locales, and fonts on demand without extracting the archive.
/// </summary>
public sealed class ComicArchiveReader : IDisposable
{
    private readonly ZipArchive _archive;
    private readonly bool _ownsStream;
    private readonly Stream _stream;

    public ComicManifest Manifest { get; }
    public ComicLayout Layout { get; }

    private ComicArchiveReader(Stream stream, bool ownsStream)
    {
        _stream = stream;
        _ownsStream = ownsStream;
        _archive = new ZipArchive(stream, ZipArchiveMode.Read, leaveOpen: true);

        ValidateMimeType();
        Manifest = ReadManifest();
        Layout = ReadLayout();
    }

    public static ComicArchiveReader Open(string filePath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(filePath);
        var fs = File.OpenRead(filePath);
        try
        {
            return new ComicArchiveReader(fs, ownsStream: true);
        }
        catch
        {
            fs.Dispose();
            throw;
        }
    }

    public static ComicArchiveReader Open(Stream stream, bool leaveOpen = false)
    {
        ArgumentNullException.ThrowIfNull(stream);
        return new ComicArchiveReader(stream, ownsStream: !leaveOpen);
    }

    public ComicLocale ReadLocale(string languageCode)
    {
        var langEntry = Manifest.Languages.FirstOrDefault(
            l => string.Equals(l.Code, languageCode, StringComparison.OrdinalIgnoreCase));

        var path = langEntry?.File ?? $"locales/{languageCode}.xml";
        var entry = GetRequiredEntry(path);
        using var stream = entry.Open();
        return ComicXmlSerializer.DeserializeLocale(stream);
    }

    public byte[] ReadPageBytes(string pageId)
    {
        var page = Manifest.Pages.FirstOrDefault(
            p => string.Equals(p.Id, pageId, StringComparison.OrdinalIgnoreCase))
            ?? throw new KeyNotFoundException($"Page '{pageId}' not found in manifest.");

        return ReadEntryBytes(page.File);
    }

    public Stream OpenPageStream(string pageId)
    {
        var page = Manifest.Pages.FirstOrDefault(
            p => string.Equals(p.Id, pageId, StringComparison.OrdinalIgnoreCase))
            ?? throw new KeyNotFoundException($"Page '{pageId}' not found in manifest.");

        return GetRequiredEntry(page.File).Open();
    }

    public byte[]? ReadFontBytes(string fontId)
    {
        var font = Manifest.Fonts.FirstOrDefault(
            f => string.Equals(f.Id, fontId, StringComparison.OrdinalIgnoreCase));

        if (font is null || string.IsNullOrWhiteSpace(font.File))
            return null;

        return ReadEntryBytes(font.File);
    }

    public ComicPackage ToPackage()
    {
        var package = new ComicPackage
        {
            Manifest = Manifest,
            Layout = Layout
        };

        foreach (var lang in Manifest.Languages)
            package.Locales[lang.Code] = ReadLocale(lang.Code);

        foreach (var page in Manifest.Pages)
            package.Pages[page.File] = ReadEntryBytes(page.File);

        foreach (var font in Manifest.Fonts)
        {
            if (!string.IsNullOrWhiteSpace(font.File))
                package.Fonts[font.File] = ReadEntryBytes(font.File);
        }

        // Keep accompanying notices when the Editor opens and saves the comic again.
        foreach (var entry in _archive.Entries.Where(entry =>
                     entry.FullName.StartsWith("fonts/licenses/", StringComparison.OrdinalIgnoreCase) &&
                     entry.FullName.EndsWith(".txt", StringComparison.OrdinalIgnoreCase)))
            package.Fonts[entry.FullName] = ReadEntryBytes(entry.FullName);

        return package;
    }

    private void ValidateMimeType()
    {
        var entry = _archive.GetEntry(ComicConstants.MimeTypeEntry);
        if (entry is null)
            return; // Tolerate archives without optional mimetype entry

        using var reader = new StreamReader(entry.Open(), Encoding.ASCII);
        var mime = reader.ReadToEnd().Trim();
        if (!string.Equals(mime, ComicConstants.MimeType, StringComparison.Ordinal))
            throw new InvalidDataException($"Invalid ComicISO mimetype: '{mime}'.");
    }

    private ComicManifest ReadManifest()
    {
        var entry = GetRequiredEntry(ComicConstants.ManifestEntry);
        using var stream = entry.Open();
        return ComicXmlSerializer.DeserializeManifest(stream);
    }

    private ComicLayout ReadLayout()
    {
        var entry = _archive.GetEntry(ComicConstants.LayoutEntry);
        if (entry is null)
            return new ComicLayout();

        using var stream = entry.Open();
        return ComicXmlSerializer.DeserializeLayout(stream);
    }

    private byte[] ReadEntryBytes(string entryPath)
    {
        var entry = GetRequiredEntry(entryPath);
        using var stream = entry.Open();
        using var ms = new MemoryStream();
        stream.CopyTo(ms);
        return ms.ToArray();
    }

    private ZipArchiveEntry GetRequiredEntry(string entryPath)
    {
        var normalized = entryPath.Replace('\\', '/').TrimStart('/');
        return _archive.GetEntry(normalized)
            ?? throw new FileNotFoundException($"Entry '{normalized}' not found in .ciso archive.");
    }

    public void Dispose()
    {
        _archive.Dispose();
        if (_ownsStream)
            _stream.Dispose();
    }
}
