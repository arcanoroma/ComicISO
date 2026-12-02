using System.Globalization;
using System.Xml;
using System.Xml.Linq;

namespace ComicISO.Rendering;

public sealed record TextSpan(
    string Text,
    bool Bold = false,
    bool Italic = false,
    string? ColorHex = null,
    double? FontSizeOverride = null,
    bool IsLineBreak = false);

/// <summary>
/// Parses lightweight inline XML comic markup (&lt;b&gt;, &lt;i&gt;, &lt;br/&gt;, &lt;span&gt;)
/// into flat styled <see cref="TextSpan"/> runs.
/// </summary>
public static class RichTextParser
{
    public static IReadOnlyList<TextSpan> Parse(string content, bool defaultBold = false, bool defaultItalic = false)
    {
        var result = new List<TextSpan>();
        if (string.IsNullOrEmpty(content))
            return result;

        try
        {
            var root = XElement.Parse($"<root>{content}</root>", LoadOptions.PreserveWhitespace);
            WalkNodes(root, defaultBold, defaultItalic, color: null, fontSize: null, result);
            return result;
        }
        catch (XmlException)
        {
            AppendPlainText(content, defaultBold, defaultItalic, null, null, result);
            return result;
        }
    }

    private static void WalkNodes(
        XElement parent,
        bool bold,
        bool italic,
        string? color,
        double? fontSize,
        List<TextSpan> output)
    {
        foreach (var node in parent.Nodes())
        {
            if (node is XText textNode)
            {
                AppendPlainText(textNode.Value, bold, italic, color, fontSize, output);
            }
            else if (node is XElement el)
            {
                var tag = el.Name.LocalName.ToLowerInvariant();
                switch (tag)
                {
                    case "br":
                        output.Add(new TextSpan(string.Empty, bold, italic, color, fontSize, IsLineBreak: true));
                        break;
                    case "b" or "strong":
                        WalkNodes(el, true, italic, color, fontSize, output);
                        break;
                    case "i" or "em":
                        WalkNodes(el, bold, true, color, fontSize, output);
                        break;
                    case "span":
                        var spanColor = (string?)el.Attribute("color") ?? color;
                        var spanSize = double.TryParse((string?)el.Attribute("size"), NumberStyles.Float, CultureInfo.InvariantCulture, out var parsed)
                            ? parsed
                            : fontSize;
                        WalkNodes(el, bold, italic, spanColor, spanSize, output);
                        break;
                    default:
                        WalkNodes(el, bold, italic, color, fontSize, output);
                        break;
                }
            }
        }
    }

    private static void AppendPlainText(
        string text,
        bool bold,
        bool italic,
        string? color,
        double? fontSize,
        List<TextSpan> output)
    {
        var normalized = text.Replace("\r\n", "\n").Replace('\r', '\n');
        var parts = normalized.Split('\n');
        for (var i = 0; i < parts.Length; i++)
        {
            if (i > 0)
                output.Add(new TextSpan(string.Empty, bold, italic, color, fontSize, IsLineBreak: true));

            if (parts[i].Length > 0)
                output.Add(new TextSpan(parts[i], bold, italic, color, fontSize));
        }
    }
}
