namespace ComicISO.Format.Models;

public enum TextAlignment
{
    Left,
    Center,
    Right,
    Justify
}

public enum VerticalAlignment
{
    Top,
    Middle,
    Bottom
}

public enum WritingMode
{
    HorizontalTb,
    VerticalRl
}

public enum RegionType
{
    Speech,
    Thought,
    Shout,
    Caption,
    Sfx
}

public sealed class ComicLayout
{
    public string Version { get; set; } = ComicConstants.FormatVersion;
    public List<TextStyle> Styles { get; set; } = [];
    public List<PageLayout> Pages { get; set; } = [];
}

public sealed class TextStyle
{
    public string Id { get; set; } = string.Empty;
    public string? FontId { get; set; }
    public double FontSize { get; set; } = 32;
    public double? MinFontSize { get; set; }
    public double? MaxFontSize { get; set; }
    public string Color { get; set; } = "#111111";
    public string? StrokeColor { get; set; }
    public double? StrokeWidth { get; set; }
    public TextAlignment Align { get; set; } = TextAlignment.Center;
    public VerticalAlignment VerticalAlign { get; set; } = VerticalAlignment.Middle;
    public double LineHeight { get; set; } = 1.15;
    public double LetterSpacing { get; set; }
    public WritingMode WritingMode { get; set; } = WritingMode.HorizontalTb;
    public bool Uppercase { get; set; }
    public bool Bold { get; set; }
    public bool Italic { get; set; }
}

public sealed class PageLayout
{
    public string PageId { get; set; } = string.Empty;
    public List<TextRegion> Regions { get; set; } = [];
}

public sealed class TextRegion
{
    public string Id { get; set; } = string.Empty;
    public RegionType Type { get; set; } = RegionType.Speech;
    public string? StyleId { get; set; }
    public int ZIndex { get; set; }
    public double Rotation { get; set; }
    public bool AutoFit { get; set; } = true;
    public RegionShape Shape { get; set; } = new RectShape();
    public RegionPadding? Padding { get; set; }
    public RegionBackground? Background { get; set; }
    /// <summary>
    /// Language already lettered in the page artwork. Its locale entry is an editable
    /// transcription; only other languages with non-empty text are rendered over the artwork.
    /// Null retains the legacy clean-artwork rendering behavior.
    /// </summary>
    public string? OriginalLanguage { get; set; }
}

public abstract record RegionShape;

public sealed record RectShape(double X = 0, double Y = 0, double Width = 0, double Height = 0) : RegionShape;

public sealed record EllipseShape(double Cx = 0, double Cy = 0, double Rx = 0, double Ry = 0) : RegionShape;

public readonly record struct Point2D(double X, double Y);

public sealed record PolygonShape(IReadOnlyList<Point2D> Points) : RegionShape;

public sealed record RegionPadding(double Top = 0, double Right = 0, double Bottom = 0, double Left = 0);

public sealed record RegionBackground(string Color = "#FFFFFF", double Opacity = 1.0);
