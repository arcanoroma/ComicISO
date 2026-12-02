namespace ComicISO.Format.Models;

public enum ReadingDirection
{
    Ltr,
    Rtl
}

public sealed class ComicManifest
{
    public string Version { get; set; } = ComicConstants.FormatVersion;
    public ComicMetadata Metadata { get; set; } = new();
    public List<LanguageEntry> Languages { get; set; } = [];
    public List<FontEntry> Fonts { get; set; } = [];
    public List<PageEntry> Pages { get; set; } = [];
}

public sealed class ComicMetadata
{
    public string Id { get; set; } = Guid.NewGuid().ToString();
    public string Title { get; set; } = string.Empty;
    public string? Series { get; set; }
    public string? Issue { get; set; }
    public List<ComicAuthor> Authors { get; set; } = [];
    public string? Publisher { get; set; }
    public int? Year { get; set; }
    public ReadingDirection ReadingDirection { get; set; } = ReadingDirection.Ltr;
    public string DefaultLanguage { get; set; } = "en";
    public string? CoverPage { get; set; }
}

public sealed class ComicAuthor
{
    public string Role { get; set; } = "author";
    public string Name { get; set; } = string.Empty;
}

public sealed class LanguageEntry
{
    public string Code { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public string File { get; set; } = string.Empty;
}

public sealed class FontEntry
{
    public string Id { get; set; } = string.Empty;
    public string Family { get; set; } = string.Empty;
    public string? File { get; set; }
    public string? Fallback { get; set; } = "sans-serif";
}

public sealed class PageEntry
{
    public string Id { get; set; } = string.Empty;
    public string File { get; set; } = string.Empty;
    public int Width { get; set; }
    public int Height { get; set; }
    public bool Spread { get; set; }
}
