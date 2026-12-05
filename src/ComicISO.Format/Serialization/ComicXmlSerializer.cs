using System.Globalization;
using System.Text;
using System.Xml;
using System.Xml.Linq;
using ComicISO.Format.Models;

namespace ComicISO.Format.Serialization;

public static class ComicXmlSerializer
{
    private static readonly XNamespace ManifestNs = ComicConstants.ManifestNamespace;
    private static readonly XNamespace LayoutNs = ComicConstants.LayoutNamespace;
    private static readonly XNamespace LocaleNs = ComicConstants.LocaleNamespace;

    // --- MANIFEST ---

    public static XDocument SerializeManifest(ComicManifest manifest)
    {
        var meta = manifest.Metadata;
        var metadataEl = new XElement(ManifestNs + "metadata",
            new XElement(ManifestNs + "id", meta.Id),
            new XElement(ManifestNs + "title", meta.Title));

        if (!string.IsNullOrWhiteSpace(meta.Series))
            metadataEl.Add(new XElement(ManifestNs + "series", meta.Series));
        if (!string.IsNullOrWhiteSpace(meta.Issue))
            metadataEl.Add(new XElement(ManifestNs + "issue", meta.Issue));

        if (meta.Authors.Count > 0)
        {
            metadataEl.Add(new XElement(ManifestNs + "authors",
                meta.Authors.Select(a => new XElement(ManifestNs + "author",
                    new XAttribute("role", a.Role), a.Name))));
        }

        if (!string.IsNullOrWhiteSpace(meta.Publisher))
            metadataEl.Add(new XElement(ManifestNs + "publisher", meta.Publisher));
        if (meta.Year.HasValue)
            metadataEl.Add(new XElement(ManifestNs + "year", meta.Year.Value.ToString(CultureInfo.InvariantCulture)));

        metadataEl.Add(new XElement(ManifestNs + "readingDirection",
            meta.ReadingDirection == ReadingDirection.Rtl ? "rtl" : "ltr"));
        metadataEl.Add(new XElement(ManifestNs + "defaultLanguage", meta.DefaultLanguage));

        if (!string.IsNullOrWhiteSpace(meta.CoverPage))
            metadataEl.Add(new XElement(ManifestNs + "coverPage", meta.CoverPage));

        var root = new XElement(ManifestNs + "comic",
            new XAttribute("version", manifest.Version),
            metadataEl,
            new XElement(ManifestNs + "languages",
                manifest.Languages.Select(l => new XElement(ManifestNs + "language",
                    new XAttribute("code", l.Code),
                    new XAttribute("name", l.Name),
                    new XAttribute("file", l.File)))),
            new XElement(ManifestNs + "fonts",
                manifest.Fonts.Select(f =>
                {
                    var el = new XElement(ManifestNs + "font",
                        new XAttribute("id", f.Id),
                        new XAttribute("family", f.Family));
                    if (!string.IsNullOrWhiteSpace(f.File))
                        el.Add(new XAttribute("file", f.File));
                    if (!string.IsNullOrWhiteSpace(f.Fallback))
                        el.Add(new XAttribute("fallback", f.Fallback));
                    return el;
                })),
            new XElement(ManifestNs + "pages",
                manifest.Pages.Select(p => new XElement(ManifestNs + "page",
                    new XAttribute("id", p.Id),
                    new XAttribute("file", p.File),
                    new XAttribute("width", p.Width.ToString(CultureInfo.InvariantCulture)),
                    new XAttribute("height", p.Height.ToString(CultureInfo.InvariantCulture)),
                    new XAttribute("spread", p.Spread ? "true" : "false")))));

        return new XDocument(new XDeclaration("1.0", "utf-8", null), root);
    }

    public static ComicManifest DeserializeManifest(Stream stream)
    {
        var doc = XDocument.Load(stream);
        var root = doc.Root ?? throw new InvalidDataException("Missing root element in manifest.xml.");
        var ns = root.Name.Namespace;

        var manifest = new ComicManifest
        {
            Version = (string?)root.Attribute("version") ?? ComicConstants.FormatVersion
        };

        var metaEl = root.Element(ns + "metadata");
        if (metaEl is not null)
        {
            manifest.Metadata = new ComicMetadata
            {
                Id = (string?)metaEl.Element(ns + "id") ?? Guid.NewGuid().ToString(),
                Title = (string?)metaEl.Element(ns + "title") ?? string.Empty,
                Series = (string?)metaEl.Element(ns + "series"),
                Issue = (string?)metaEl.Element(ns + "issue"),
                Publisher = (string?)metaEl.Element(ns + "publisher"),
                Year = ParseInt((string?)metaEl.Element(ns + "year")),
                ReadingDirection = string.Equals((string?)metaEl.Element(ns + "readingDirection"), "rtl", StringComparison.OrdinalIgnoreCase)
                    ? ReadingDirection.Rtl
                    : ReadingDirection.Ltr,
                DefaultLanguage = (string?)metaEl.Element(ns + "defaultLanguage") ?? "en",
                CoverPage = (string?)metaEl.Element(ns + "coverPage"),
                Authors = metaEl.Element(ns + "authors")?.Elements(ns + "author")
                    .Select(a => new ComicAuthor
                    {
                        Role = (string?)a.Attribute("role") ?? "author",
                        Name = a.Value
                    }).ToList() ?? []
            };
        }

        manifest.Languages = root.Element(ns + "languages")?.Elements(ns + "language")
            .Select(l => new LanguageEntry
            {
                Code = (string?)l.Attribute("code") ?? string.Empty,
                Name = (string?)l.Attribute("name") ?? string.Empty,
                File = (string?)l.Attribute("file") ?? string.Empty
            }).ToList() ?? [];

        manifest.Fonts = root.Element(ns + "fonts")?.Elements(ns + "font")
            .Select(f => new FontEntry
            {
                Id = (string?)f.Attribute("id") ?? string.Empty,
                Family = (string?)f.Attribute("family") ?? string.Empty,
                File = (string?)f.Attribute("file"),
                Fallback = (string?)f.Attribute("fallback")
            }).ToList() ?? [];

        manifest.Pages = root.Element(ns + "pages")?.Elements(ns + "page")
            .Select(p => new PageEntry
            {
                Id = (string?)p.Attribute("id") ?? string.Empty,
                File = (string?)p.Attribute("file") ?? string.Empty,
                Width = ParseInt((string?)p.Attribute("width")) ?? 0,
                Height = ParseInt((string?)p.Attribute("height")) ?? 0,
                Spread = ParseBool((string?)p.Attribute("spread")) ?? false
            }).ToList() ?? [];

        return manifest;
    }

    // --- LAYOUT ---

    public static XDocument SerializeLayout(ComicLayout layout)
    {
        var stylesEl = new XElement(LayoutNs + "styles",
            layout.Styles.Select(s =>
            {
                var el = new XElement(LayoutNs + "style",
                    new XAttribute("id", s.Id),
                    new XAttribute("fontSize", FormatDouble(s.FontSize)),
                    new XAttribute("color", s.Color),
                    new XAttribute("align", s.Align.ToString().ToLowerInvariant()),
                    new XAttribute("verticalAlign", s.VerticalAlign.ToString().ToLowerInvariant()),
                    new XAttribute("lineHeight", FormatDouble(s.LineHeight)),
                    new XAttribute("writingMode", FormatWritingMode(s.WritingMode)));

                if (!string.IsNullOrWhiteSpace(s.FontId))
                    el.Add(new XAttribute("fontId", s.FontId));
                if (s.MinFontSize.HasValue)
                    el.Add(new XAttribute("minFontSize", FormatDouble(s.MinFontSize.Value)));
                if (s.MaxFontSize.HasValue)
                    el.Add(new XAttribute("maxFontSize", FormatDouble(s.MaxFontSize.Value)));
                if (!string.IsNullOrWhiteSpace(s.StrokeColor))
                    el.Add(new XAttribute("strokeColor", s.StrokeColor));
                if (s.StrokeWidth.HasValue)
                    el.Add(new XAttribute("strokeWidth", FormatDouble(s.StrokeWidth.Value)));
                if (s.LetterSpacing != 0)
                    el.Add(new XAttribute("letterSpacing", FormatDouble(s.LetterSpacing)));
                if (s.Uppercase)
                    el.Add(new XAttribute("uppercase", "true"));
                if (s.Bold)
                    el.Add(new XAttribute("bold", "true"));
                if (s.Italic)
                    el.Add(new XAttribute("italic", "true"));

                return el;
            }));

        var pagesEl = new XElement(LayoutNs + "pages",
            layout.Pages.Select(p => new XElement(LayoutNs + "page",
                new XAttribute("id", p.PageId),
                p.Regions.Select(r =>
                {
                    var regionEl = new XElement(LayoutNs + "region",
                        new XAttribute("id", r.Id),
                        new XAttribute("type", r.Type.ToString().ToLowerInvariant()),
                        new XAttribute("zIndex", r.ZIndex.ToString(CultureInfo.InvariantCulture)),
                        new XAttribute("rotation", FormatDouble(r.Rotation)),
                        new XAttribute("autoFit", r.AutoFit ? "true" : "false"));

                    if (!string.IsNullOrWhiteSpace(r.StyleId))
                        regionEl.Add(new XAttribute("style", r.StyleId));
                    if (!string.IsNullOrWhiteSpace(r.OriginalLanguage))
                        regionEl.Add(new XAttribute("originalLanguage", r.OriginalLanguage));

                    regionEl.Add(SerializeShape(r.Shape));

                    if (r.Padding is not null)
                    {
                        regionEl.Add(new XElement(LayoutNs + "padding",
                            new XAttribute("top", FormatDouble(r.Padding.Top)),
                            new XAttribute("right", FormatDouble(r.Padding.Right)),
                            new XAttribute("bottom", FormatDouble(r.Padding.Bottom)),
                            new XAttribute("left", FormatDouble(r.Padding.Left))));
                    }

                    if (r.Background is not null)
                    {
                        regionEl.Add(new XElement(LayoutNs + "background",
                            new XAttribute("color", r.Background.Color),
                            new XAttribute("opacity", FormatDouble(r.Background.Opacity))));
                    }

                    return regionEl;
                }))));

        var root = new XElement(LayoutNs + "layout",
            new XAttribute("version", layout.Version),
            stylesEl,
            pagesEl);

        return new XDocument(new XDeclaration("1.0", "utf-8", null), root);
    }

    public static ComicLayout DeserializeLayout(Stream stream)
    {
        var doc = XDocument.Load(stream);
        var root = doc.Root ?? throw new InvalidDataException("Missing root element in layout.xml.");
        var ns = root.Name.Namespace;

        var layout = new ComicLayout
        {
            Version = (string?)root.Attribute("version") ?? ComicConstants.FormatVersion
        };

        layout.Styles = root.Element(ns + "styles")?.Elements(ns + "style")
            .Select(s => new TextStyle
            {
                Id = (string?)s.Attribute("id") ?? string.Empty,
                FontId = (string?)s.Attribute("fontId"),
                FontSize = ParseDouble((string?)s.Attribute("fontSize")) ?? 32,
                MinFontSize = ParseDouble((string?)s.Attribute("minFontSize")),
                MaxFontSize = ParseDouble((string?)s.Attribute("maxFontSize")),
                Color = (string?)s.Attribute("color") ?? "#111111",
                StrokeColor = (string?)s.Attribute("strokeColor"),
                StrokeWidth = ParseDouble((string?)s.Attribute("strokeWidth")),
                Align = ParseEnum((string?)s.Attribute("align"), TextAlignment.Center),
                VerticalAlign = ParseEnum((string?)s.Attribute("verticalAlign"), VerticalAlignment.Middle),
                LineHeight = ParseDouble((string?)s.Attribute("lineHeight")) ?? 1.15,
                LetterSpacing = ParseDouble((string?)s.Attribute("letterSpacing")) ?? 0,
                WritingMode = ParseWritingMode((string?)s.Attribute("writingMode")) ?? WritingMode.HorizontalTb,
                Uppercase = ParseBool((string?)s.Attribute("uppercase")) ?? false,
                Bold = ParseBool((string?)s.Attribute("bold")) ?? false,
                Italic = ParseBool((string?)s.Attribute("italic")) ?? false
            }).ToList() ?? [];

        layout.Pages = root.Element(ns + "pages")?.Elements(ns + "page")
            .Select(p => new PageLayout
            {
                PageId = (string?)p.Attribute("id") ?? string.Empty,
                Regions = p.Elements(ns + "region").Select(r =>
                {
                    var paddingEl = r.Element(ns + "padding");
                    var bgEl = r.Element(ns + "background");

                    return new TextRegion
                    {
                        Id = (string?)r.Attribute("id") ?? string.Empty,
                        Type = ParseEnum((string?)r.Attribute("type"), RegionType.Speech),
                        StyleId = (string?)r.Attribute("style"),
                        OriginalLanguage = (string?)r.Attribute("originalLanguage"),
                        ZIndex = ParseInt((string?)r.Attribute("zIndex")) ?? 0,
                        Rotation = ParseDouble((string?)r.Attribute("rotation")) ?? 0,
                        AutoFit = ParseBool((string?)r.Attribute("autoFit")) ?? true,
                        Shape = DeserializeShape(r.Element(ns + "shape")),
                        Padding = paddingEl is null
                            ? null
                            : new RegionPadding(
                                ParseDouble((string?)paddingEl.Attribute("top")) ?? 0,
                                ParseDouble((string?)paddingEl.Attribute("right")) ?? 0,
                                ParseDouble((string?)paddingEl.Attribute("bottom")) ?? 0,
                                ParseDouble((string?)paddingEl.Attribute("left")) ?? 0),
                        Background = bgEl is null
                            ? null
                            : new RegionBackground(
                                (string?)bgEl.Attribute("color") ?? "#FFFFFF",
                                ParseDouble((string?)bgEl.Attribute("opacity")) ?? 1.0)
                    };
                }).ToList()
            }).ToList() ?? [];

        return layout;
    }

    // --- LOCALE ---

    public static XDocument SerializeLocale(ComicLocale locale)
    {
        var root = new XElement(LocaleNs + "locale",
            new XAttribute("version", locale.Version),
            new XAttribute("lang", locale.Language));

        if (locale.Metadata is not null &&
            (!string.IsNullOrWhiteSpace(locale.Metadata.Title) || !string.IsNullOrWhiteSpace(locale.Metadata.Translator)))
        {
            var metaEl = new XElement(LocaleNs + "metadata");
            if (!string.IsNullOrWhiteSpace(locale.Metadata.Title))
                metaEl.Add(new XElement(LocaleNs + "title", locale.Metadata.Title));
            if (!string.IsNullOrWhiteSpace(locale.Metadata.Translator))
                metaEl.Add(new XElement(LocaleNs + "translator", locale.Metadata.Translator));
            root.Add(metaEl);
        }

        var entriesEl = new XElement(LocaleNs + "entries",
            locale.Entries.Select(e =>
            {
                var entryEl = new XElement(LocaleNs + "entry",
                    new XAttribute("regionId", e.RegionId));

                if (!string.IsNullOrWhiteSpace(e.FontId))
                    entryEl.Add(new XAttribute("fontId", e.FontId));
                if (e.FontSize.HasValue)
                    entryEl.Add(new XAttribute("fontSize", FormatDouble(e.FontSize.Value)));
                if (e.WritingMode.HasValue)
                    entryEl.Add(new XAttribute("writingMode", FormatWritingMode(e.WritingMode.Value)));
                if (e.Rotation.HasValue)
                    entryEl.Add(new XAttribute("rotation", FormatDouble(e.Rotation.Value)));
                if (e.OffsetX.HasValue)
                    entryEl.Add(new XAttribute("offsetX", FormatDouble(e.OffsetX.Value)));
                if (e.OffsetY.HasValue)
                    entryEl.Add(new XAttribute("offsetY", FormatDouble(e.OffsetY.Value)));

                AppendRichContent(entryEl, e.Content, LocaleNs);
                return entryEl;
            }));

        root.Add(entriesEl);
        return new XDocument(new XDeclaration("1.0", "utf-8", null), root);
    }

    public static ComicLocale DeserializeLocale(Stream stream)
    {
        var doc = XDocument.Load(stream, LoadOptions.PreserveWhitespace);
        var root = doc.Root ?? throw new InvalidDataException("Missing root element in locale XML.");
        var ns = root.Name.Namespace;

        var locale = new ComicLocale
        {
            Version = (string?)root.Attribute("version") ?? ComicConstants.FormatVersion,
            Language = (string?)root.Attribute("lang") ?? string.Empty
        };

        var metaEl = root.Element(ns + "metadata");
        if (metaEl is not null)
        {
            locale.Metadata = new LocaleMetadata
            {
                Title = (string?)metaEl.Element(ns + "title"),
                Translator = (string?)metaEl.Element(ns + "translator")
            };
        }

        locale.Entries = root.Element(ns + "entries")?.Elements(ns + "entry")
            .Select(e => new LocaleEntry
            {
                RegionId = (string?)e.Attribute("regionId") ?? string.Empty,
                FontId = (string?)e.Attribute("fontId"),
                FontSize = ParseDouble((string?)e.Attribute("fontSize")),
                WritingMode = ParseWritingMode((string?)e.Attribute("writingMode")),
                Rotation = ParseDouble((string?)e.Attribute("rotation")),
                OffsetX = ParseDouble((string?)e.Attribute("offsetX")),
                OffsetY = ParseDouble((string?)e.Attribute("offsetY")),
                Content = ExtractInnerContent(e)
            }).ToList() ?? [];

        return locale;
    }

    // --- HELPERS ---

    public static void WriteDocument(XDocument document, Stream destination)
    {
        var settings = new XmlWriterSettings
        {
            Encoding = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false),
            Indent = true,
            NewLineChars = "\n"
        };

        using var writer = XmlWriter.Create(destination, settings);
        document.Save(writer);
    }

    private static XElement SerializeShape(RegionShape shape) => shape switch
    {
        RectShape r => new XElement(LayoutNs + "shape",
            new XAttribute("type", "rect"),
            new XAttribute("x", FormatDouble(r.X)),
            new XAttribute("y", FormatDouble(r.Y)),
            new XAttribute("width", FormatDouble(r.Width)),
            new XAttribute("height", FormatDouble(r.Height))),
        EllipseShape e => new XElement(LayoutNs + "shape",
            new XAttribute("type", "ellipse"),
            new XAttribute("cx", FormatDouble(e.Cx)),
            new XAttribute("cy", FormatDouble(e.Cy)),
            new XAttribute("rx", FormatDouble(e.Rx)),
            new XAttribute("ry", FormatDouble(e.Ry))),
        PolygonShape p => new XElement(LayoutNs + "shape",
            new XAttribute("type", "polygon"),
            new XAttribute("points", string.Join(' ', p.Points.Select(pt => $"{FormatDouble(pt.X)},{FormatDouble(pt.Y)}")))),
        _ => throw new NotSupportedException($"Unsupported shape type: {shape.GetType().Name}")
    };

    private static RegionShape DeserializeShape(XElement? el)
    {
        if (el is null)
            return new RectShape();

        var type = ((string?)el.Attribute("type") ?? "rect").ToLowerInvariant();
        return type switch
        {
            "rect" => new RectShape(
                ParseDouble((string?)el.Attribute("x")) ?? 0,
                ParseDouble((string?)el.Attribute("y")) ?? 0,
                ParseDouble((string?)el.Attribute("width")) ?? 0,
                ParseDouble((string?)el.Attribute("height")) ?? 0),
            "ellipse" => new EllipseShape(
                ParseDouble((string?)el.Attribute("cx")) ?? 0,
                ParseDouble((string?)el.Attribute("cy")) ?? 0,
                ParseDouble((string?)el.Attribute("rx")) ?? 0,
                ParseDouble((string?)el.Attribute("ry")) ?? 0),
            "polygon" => new PolygonShape(ParsePoints((string?)el.Attribute("points"))),
            _ => new RectShape()
        };
    }

    private static IReadOnlyList<Point2D> ParsePoints(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw))
            return [];

        var list = new List<Point2D>();
        foreach (var token in raw.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries))
        {
            var parts = token.Split(',');
            if (parts.Length == 2 &&
                double.TryParse(parts[0], NumberStyles.Float, CultureInfo.InvariantCulture, out var x) &&
                double.TryParse(parts[1], NumberStyles.Float, CultureInfo.InvariantCulture, out var y))
            {
                list.Add(new Point2D(x, y));
            }
        }
        return list;
    }

    private static void AppendRichContent(XElement target, string content, XNamespace ns)
    {
        if (string.IsNullOrEmpty(content))
            return;

        // Try parsing inline XML tags (<b>, <i>, <br/>, <span>) cleanly; fall back to plain text.
        if (content.Contains('<'))
        {
            try
            {
                var wrapper = XElement.Parse($"<root xmlns=\"{ns.NamespaceName}\">{content}</root>", LoadOptions.PreserveWhitespace);
                foreach (var node in wrapper.Nodes())
                    target.Add(node);
                return;
            }
            catch (XmlException)
            {
                // Content is plain text containing '<', store safely as text node.
            }
        }

        target.Value = content;
    }

    private static string ExtractInnerContent(XElement element)
    {
        var sb = new StringBuilder();
        foreach (var node in element.Nodes())
        {
            if (node is XText text)
            {
                sb.Append(text.Value);
            }
            else if (node is XElement child)
            {
                sb.Append(StripNamespace(child).ToString(SaveOptions.DisableFormatting));
            }
        }
        return sb.ToString();
    }

    private static XElement StripNamespace(XElement element)
    {
        var copy = new XElement(element.Name.LocalName,
            element.Attributes().Where(a => !a.IsNamespaceDeclaration));

        foreach (var node in element.Nodes())
        {
            copy.Add(node is XElement child ? StripNamespace(child) : node);
        }

        return copy;
    }

    private static string FormatDouble(double value) =>
        value.ToString("0.####", CultureInfo.InvariantCulture);

    private static string FormatWritingMode(WritingMode mode) => mode switch
    {
        WritingMode.VerticalRl => "vertical-rl",
        _ => "horizontal-tb"
    };

    private static WritingMode? ParseWritingMode(string? value) => value?.ToLowerInvariant() switch
    {
        "vertical-rl" => WritingMode.VerticalRl,
        "horizontal-tb" => WritingMode.HorizontalTb,
        _ => null
    };

    private static double? ParseDouble(string? value) =>
        double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out var v) ? v : null;

    private static int? ParseInt(string? value) =>
        int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var v) ? v : null;

    private static bool? ParseBool(string? value) =>
        bool.TryParse(value, out var v) ? v : null;

    private static TEnum ParseEnum<TEnum>(string? value, TEnum fallback) where TEnum : struct, Enum =>
        Enum.TryParse<TEnum>(value, ignoreCase: true, out var result) ? result : fallback;
}
