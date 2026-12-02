using ComicISO.Format.Models;

namespace ComicISO.Format;

/// <summary>
/// In-memory representation of a ComicISO (.ciso) package for creation and editing.
/// </summary>
public sealed class ComicPackage
{
    public ComicManifest Manifest { get; set; } = new();
    public ComicLayout Layout { get; set; } = new();

    /// <summary>
    /// Localized text tables keyed by BCP-47 language code (e.g., "en", "it", "ja").
    /// </summary>
    public Dictionary<string, ComicLocale> Locales { get; } = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// Clean artwork page bytes keyed by archive path (e.g., "pages/001.webp").
    /// </summary>
    public Dictionary<string, byte[]> Pages { get; } = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// Optional embedded font bytes keyed by archive path (e.g., "fonts/komika-axis.ttf").
    /// </summary>
    public Dictionary<string, byte[]> Fonts { get; } = new(StringComparer.OrdinalIgnoreCase);
}
