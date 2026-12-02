namespace ComicISO.Format;

/// <summary>
/// Format constants, entry names, and XML namespaces for ComicISO (.ciso) v1.0.
/// </summary>
public static class ComicConstants
{
    public const string FormatVersion = "1.0";
    public const string FileExtension = ".ciso";
    public const string MimeType = "application/vnd.comiciso+zip";

    public const string MimeTypeEntry = "mimetype";
    public const string ManifestEntry = "manifest.xml";
    public const string LayoutEntry = "layout.xml";

    public const string ManifestNamespace = "https://comiciso.org/ns/manifest/1.0";
    public const string LayoutNamespace = "https://comiciso.org/ns/layout/1.0";
    public const string LocaleNamespace = "https://comiciso.org/ns/locale/1.0";
}
