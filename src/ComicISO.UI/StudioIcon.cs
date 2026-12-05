using System.Globalization;
using System.Xml.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Platform;
using Avalonia.Controls.Shapes;

namespace ComicISO.UI;

/// <summary>Renders the original bundled Lucide SVG geometry using native vector controls.</summary>
public static class StudioIcon
{
    public static Control Create(string name, double size = 17, IBrush? color = null)
    {
        using var stream = AssetLoader.Open(new Uri($"avares://ComicISO.UI/Assets/Icons/{name}.svg"));
        var root = XDocument.Load(stream).Root!;
        var canvas = new Canvas { Width = 24, Height = 24 };
        foreach (var element in root.Elements())
        {
            Geometry? geometry = element.Name.LocalName switch
            {
                "path" => Geometry.Parse((string)element.Attribute("d")!),
                "circle" => new EllipseGeometry(new Rect(Number(element, "cx") - Number(element, "r"), Number(element, "cy") - Number(element, "r"), Number(element, "r") * 2, Number(element, "r") * 2)),
                "rect" => new RectangleGeometry(new Rect(Number(element, "x"), Number(element, "y"), Number(element, "width"), Number(element, "height")), Number(element, "rx"), Number(element, "rx")),
                "line" => Geometry.Parse($"M {Number(element, "x1").ToString(CultureInfo.InvariantCulture)} {Number(element, "y1").ToString(CultureInfo.InvariantCulture)} L {Number(element, "x2").ToString(CultureInfo.InvariantCulture)} {Number(element, "y2").ToString(CultureInfo.InvariantCulture)}"),
                _ => null
            };
            if (geometry is null)
                continue;
            canvas.Children.Add(new Avalonia.Controls.Shapes.Path
            {
                Data = geometry,
                Stroke = color ?? StudioTheme.Secondary,
                StrokeThickness = 1.7,
                StrokeLineCap = PenLineCap.Round,
                StrokeJoin = PenLineJoin.Round
            });
        }
        return new Viewbox { Width = size, Height = size, Child = canvas, IsHitTestVisible = false };
    }

    private static double Number(XElement element, string name) =>
        double.TryParse((string?)element.Attribute(name), NumberStyles.Float, CultureInfo.InvariantCulture, out var value) ? value : 0;

    public static StackPanel Label(string icon, string label, IBrush? color = null) => new()
    {
        Orientation = Avalonia.Layout.Orientation.Horizontal,
        Spacing = 8,
        Children =
        {
            Create(icon, 17, color),
            new TextBlock { Text = label, Foreground = color ?? StudioTheme.Text, VerticalAlignment = Avalonia.Layout.VerticalAlignment.Center }
        }
    };
}
