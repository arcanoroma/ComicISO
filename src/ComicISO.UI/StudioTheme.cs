using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Styling;
using Avalonia.Themes.Fluent;

namespace ComicISO.UI;

public static class StudioTheme
{
    public static readonly FontFamily InterfaceFont = new("avares://ComicISO.UI/Assets#Inter");
    public static readonly IBrush Text = Brush("#E8EEF9");
    public static readonly IBrush Secondary = Brush("#A5B2CC");
    public static readonly IBrush Muted = Brush("#7585A3");
    public static readonly IBrush Panel = Brush("#DE141C2C");
    public static readonly IBrush Surface = Brush("#192338");
    public static readonly IBrush Field = Brush("#0F1829");
    public static readonly IBrush Line = Brush("#29374D");
    public static readonly IBrush Accent = Brush("#75BAFF");
    public static readonly IBrush Cyan = Brush("#7DDDEE");
    public static readonly IBrush AccentGradient = Gradient("#417FEA", "#765BE8", "#4EACDD");
    public static readonly IBrush Backdrop = Gradient("#111C2E", "#101522", "#201B33");

    public static SolidColorBrush Brush(string color) => new(Color.Parse(color));

    public static LinearGradientBrush Gradient(string first, string middle, string last) => new()
    {
        StartPoint = new RelativePoint(0, 0, RelativeUnit.Relative),
        EndPoint = new RelativePoint(1, 1, RelativeUnit.Relative),
        GradientStops = [new GradientStop(Color.Parse(first), 0), new GradientStop(Color.Parse(middle), .55), new GradientStop(Color.Parse(last), 1)]
    };

    public static void Install(Application app)
    {
        app.RequestedThemeVariant = ThemeVariant.Dark;
        var fluent = new FluentTheme();
        fluent.Palettes[ThemeVariant.Dark] = new ColorPaletteResources
        {
            Accent = Color.Parse("#72B5FF"),
            RegionColor = Color.Parse("#111927"),
            ChromeLow = Color.Parse("#101725"),
            ChromeMedium = Color.Parse("#192438")
        };
        app.Styles.Add(fluent);
        var styles = new Styles();
        Add(styles, s => s.OfType<TemplatedControl>(),
            new Setter(TemplatedControl.FontFamilyProperty, InterfaceFont),
            new Setter(TemplatedControl.FontSizeProperty, 12d),
            new Setter(TemplatedControl.ForegroundProperty, Text));
        Add(styles, s => s.OfType<TextBlock>(),
            new Setter(TextBlock.FontFamilyProperty, InterfaceFont),
            new Setter(TextBlock.ForegroundProperty, Text));
        Add(styles, s => s.OfType<Window>(), new Setter(TemplatedControl.BackgroundProperty, Brush("#111927")));
        Add(styles, s => s.OfType<Button>(),
            new Setter(TemplatedControl.BackgroundProperty, Surface),
            new Setter(TemplatedControl.BorderBrushProperty, Line),
            new Setter(TemplatedControl.BorderThicknessProperty, new Thickness(1)),
            new Setter(TemplatedControl.CornerRadiusProperty, new CornerRadius(9)),
            new Setter(TemplatedControl.PaddingProperty, new Thickness(13, 8)),
            new Setter(Layoutable.MinHeightProperty, 34d));
        Add(styles, s => s.OfType<Button>().Class(":pointerover"),
            new Setter(TemplatedControl.BackgroundProperty, Brush("#263650")),
            new Setter(TemplatedControl.BorderBrushProperty, Brush("#516D9A")));
        Add(styles, s => s.OfType<Button>().Class(":pressed"),
            new Setter(TemplatedControl.BackgroundProperty, Brush("#314F78")));
        Add(styles, s => s.OfType<Button>().Class("primary"),
            new Setter(TemplatedControl.BackgroundProperty, AccentGradient),
            new Setter(TemplatedControl.BorderBrushProperty, Brush("#91B9FF")),
            new Setter(TemplatedControl.ForegroundProperty, Brushes.White),
            new Setter(TemplatedControl.FontWeightProperty, FontWeight.SemiBold));
        Add(styles, s => s.OfType<Button>().Class("quiet"),
            new Setter(TemplatedControl.BackgroundProperty, Brushes.Transparent),
            new Setter(TemplatedControl.BorderBrushProperty, Brushes.Transparent),
            new Setter(TemplatedControl.ForegroundProperty, Secondary));
        Add(styles, s => s.OfType<Button>().Class("active"),
            new Setter(TemplatedControl.BackgroundProperty, Brush("#243D60")),
            new Setter(TemplatedControl.BorderBrushProperty, Brush("#578DD0")),
            new Setter(TemplatedControl.ForegroundProperty, Accent));
        Add(styles, s => s.OfType<Button>().Class("danger"),
            new Setter(TemplatedControl.BackgroundProperty, Brush("#291F30")),
            new Setter(TemplatedControl.BorderBrushProperty, Brush("#644052")),
            new Setter(TemplatedControl.ForegroundProperty, Brush("#F4A8B5")));
        Add(styles, s => s.OfType<Button>().Class(":disabled"), new Setter(Visual.OpacityProperty, .42));
        Add(styles, s => s.OfType<TextBox>(),
            new Setter(TemplatedControl.BackgroundProperty, Field),
            new Setter(TemplatedControl.BorderBrushProperty, Line),
            new Setter(TemplatedControl.CornerRadiusProperty, new CornerRadius(8)),
            new Setter(TemplatedControl.PaddingProperty, new Thickness(11, 8)),
            new Setter(Layoutable.MinHeightProperty, 36d));
        Add(styles, s => s.OfType<ComboBox>(),
            new Setter(TemplatedControl.BackgroundProperty, Field),
            new Setter(TemplatedControl.BorderBrushProperty, Line),
            new Setter(TemplatedControl.CornerRadiusProperty, new CornerRadius(8)),
            new Setter(TemplatedControl.PaddingProperty, new Thickness(11, 8)),
            new Setter(Layoutable.MinHeightProperty, 36d));
        Add(styles, s => s.OfType<ListBox>(),
            new Setter(TemplatedControl.BackgroundProperty, Brushes.Transparent),
            new Setter(TemplatedControl.BorderThicknessProperty, new Thickness(0)));
        Add(styles, s => s.OfType<ListBoxItem>(),
            new Setter(TemplatedControl.CornerRadiusProperty, new CornerRadius(11)),
            new Setter(TemplatedControl.BorderThicknessProperty, new Thickness(1)),
            new Setter(TemplatedControl.BorderBrushProperty, Brushes.Transparent),
            new Setter(TemplatedControl.PaddingProperty, new Thickness(4)),
            new Setter(Layoutable.MarginProperty, new Thickness(4, 3)));
        Add(styles, s => s.OfType<ListBoxItem>().Class(":selected"),
            new Setter(TemplatedControl.BackgroundProperty, Brush("#253C5A")),
            new Setter(TemplatedControl.BorderBrushProperty, Brush("#638DCF")));
        Add(styles, s => s.OfType<ListBoxItem>().Class(":pointerover"),
            new Setter(TemplatedControl.BackgroundProperty, Brush("#253146")));
        Add(styles, s => s.OfType<Menu>(), new Setter(TemplatedControl.BackgroundProperty, Brushes.Transparent));
        Add(styles, s => s.OfType<MenuItem>(),
            new Setter(TemplatedControl.CornerRadiusProperty, new CornerRadius(7)),
            new Setter(TemplatedControl.PaddingProperty, new Thickness(12, 7)));
        Add(styles, s => s.OfType<ContextMenu>(),
            new Setter(TemplatedControl.BackgroundProperty, Surface),
            new Setter(TemplatedControl.BorderBrushProperty, Line),
            new Setter(TemplatedControl.CornerRadiusProperty, new CornerRadius(10)));
        app.Styles.Add(styles);
    }

    private static void Add(Styles styles, Func<Selector?, Selector> selector, params Setter[] setters)
    {
        var style = new Style(selector);
        foreach (var setter in setters)
            style.Setters.Add(setter);
        styles.Add(style);
    }

    public static TextBlock Eyebrow(string text) => new()
    {
        Text = text,
        FontSize = 10,
        FontWeight = FontWeight.SemiBold,
        LetterSpacing = 1.6,
        Foreground = Muted,
        VerticalAlignment = VerticalAlignment.Center
    };

    public static Border PanelFrame(Control content, Thickness? margin = null) => new()
    {
        Background = Panel,
        BorderBrush = Line,
        BorderThickness = new Thickness(1),
        CornerRadius = new CornerRadius(14),
        Margin = margin ?? new Thickness(0),
        Child = content
    };
}
