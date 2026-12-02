namespace ComicISO.Format.Models;

public sealed class ComicLocale
{
    public string Version { get; set; } = ComicConstants.FormatVersion;
    public string Language { get; set; } = string.Empty;
    public LocaleMetadata? Metadata { get; set; }
    public List<LocaleEntry> Entries { get; set; } = [];
}

public sealed class LocaleMetadata
{
    public string? Title { get; set; }
    public string? Translator { get; set; }
}

public sealed class LocaleEntry
{
    public string RegionId { get; set; } = string.Empty;

    /// <summary>
    /// Text content for the region. May contain lightweight inline XML markup
    /// such as &lt;b&gt;, &lt;i&gt;, &lt;br/&gt;, or &lt;span&gt;.
    /// </summary>
    public string Content { get; set; } = string.Empty;

    // Optional per-language overrides
    public string? FontId { get; set; }
    public double? FontSize { get; set; }
    public WritingMode? WritingMode { get; set; }
    public double? Rotation { get; set; }
    public double? OffsetX { get; set; }
    public double? OffsetY { get; set; }
}
