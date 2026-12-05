using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.VisualTree;

namespace ComicISO.UI;

public static class StudioChrome
{
    public static Control Wrap(Window window, Control content, string mode)
    {
        window.WindowDecorations = WindowDecorations.None;
        window.Background = Brushes.Transparent;
        window.TransparencyLevelHint = [WindowTransparencyLevel.AcrylicBlur, WindowTransparencyLevel.Blur];
        window.TransparencyBackgroundFallback = StudioTheme.Brush("#111927");
        window.WindowStartupLocation = WindowStartupLocation.CenterScreen;

        var dots = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 9,
            VerticalAlignment = VerticalAlignment.Center,
            Children =
            {
                Dot("#FF625A", "Chiudi", "x", window.Close),
                Dot("#FEBD35", "Riduci a icona", "minus", () => window.WindowState = WindowState.Minimized),
                Dot("#2ACD4F", "Ingrandisci o ripristina", "maximize-2", () => ToggleMaximize(window))
            }
        };
        var brand = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 12,
            VerticalAlignment = VerticalAlignment.Center,
            Children =
            {
                new TextBlock { Text = "ComicISO", FontSize = 14, FontWeight = FontWeight.SemiBold, Foreground = StudioTheme.Text },
                new Border
                {
                    Background = StudioTheme.Brush("#25324D"), BorderBrush = StudioTheme.Brush("#3B4D71"), BorderThickness = new Thickness(1),
                    CornerRadius = new CornerRadius(5), Padding = new Thickness(7, 3),
                    Child = new TextBlock { Text = mode.ToUpperInvariant(), FontSize = 9, LetterSpacing = 1.4, Foreground = StudioTheme.Accent }
                }
            }
        };
        var left = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 24, Children = { dots, brand }, VerticalAlignment = VerticalAlignment.Center };
        var title = new TextBlock
        {
            Text = window.Title, FontSize = 11, Foreground = StudioTheme.Muted,
            TextTrimming = TextTrimming.CharacterEllipsis, HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(24, 0)
        };
        var titleGrid = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*,Auto"), Height = 46, Margin = new Thickness(20, 0), Background = Brushes.Transparent };
        titleGrid.Children.Add(left);
        Grid.SetColumn(title, 1);
        titleGrid.Children.Add(title);
        var label = StudioTheme.Eyebrow(mode == "Editor" ? "LOCALIZATION STUDIO" : "READING ROOM");
        Grid.SetColumn(label, 2);
        titleGrid.Children.Add(label);
        var top = new Border { Background = StudioTheme.Brush("#8C161E30"), BorderBrush = StudioTheme.Line, BorderThickness = new Thickness(0, 0, 0, 1), Child = titleGrid };
        top.AddHandler(InputElement.PointerPressedEvent, (_, e) =>
        {
            if (!e.GetCurrentPoint(titleGrid).Properties.IsLeftButtonPressed ||
                (e.Source as Visual)?.GetSelfAndVisualAncestors().OfType<Button>().Any() == true)
                return;
            if (e.ClickCount == 2)
                ToggleMaximize(window);
            else
                window.BeginMoveDrag(e);
            e.Handled = true;
        }, RoutingStrategies.Tunnel);
        window.PropertyChanged += (_, e) =>
        {
            if (e.Property == Window.TitleProperty)
                title.Text = window.Title;
        };

        var layout = new Grid { RowDefinitions = new RowDefinitions("Auto,1,*") };
        layout.Children.Add(top);
        var accentLine = new Border { Background = StudioTheme.Gradient("#495AA44B", "#455F96D6", "#456550A4"), Height = 1 };
        Grid.SetRow(accentLine, 1);
        layout.Children.Add(accentLine);
        Grid.SetRow(content, 2);
        layout.Children.Add(content);

        var acrylic = new ExperimentalAcrylicBorder
        {
            Material = new ExperimentalAcrylicMaterial
            {
                BackgroundSource = AcrylicBackgroundSource.Digger,
                TintColor = Color.Parse("#111927"), TintOpacity = .88, MaterialOpacity = .9,
                FallbackColor = Color.Parse("#111927")
            },
            CornerRadius = new CornerRadius(16), IsHitTestVisible = false
        };
        var layered = new Grid { Background = StudioTheme.Backdrop, Children = { acrylic, layout } };
        var shell = new Border
        {
            BorderBrush = StudioTheme.Brush("#41506A"), BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(16),
            Child = layered
        };
        void UpdateClip()
        {
            var radius = window.WindowState == WindowState.Maximized ? 0 : 16;
            shell.CornerRadius = new CornerRadius(radius);
            shell.Clip = new RectangleGeometry(new Rect(shell.Bounds.Size), radius, radius);
        }
        shell.SizeChanged += (_, _) => UpdateClip();
        window.PropertyChanged += (_, e) => { if (e.Property == Window.WindowStateProperty) UpdateClip(); };
        shell.AddHandler(InputElement.PointerPressedEvent, (_, e) =>
        {
            if (!window.CanResize || window.WindowState != WindowState.Normal || !e.GetCurrentPoint(shell).Properties.IsLeftButtonPressed)
                return;
            var p = e.GetPosition(shell);
            var leftEdge = p.X < 5;
            var rightEdge = p.X > shell.Bounds.Width - 5;
            var topEdge = p.Y < 5;
            var bottomEdge = p.Y > shell.Bounds.Height - 5;
            WindowEdge? edge = (leftEdge, rightEdge, topEdge, bottomEdge) switch
            {
                (true, _, true, _) => WindowEdge.NorthWest,
                (true, _, _, true) => WindowEdge.SouthWest,
                (_, true, true, _) => WindowEdge.NorthEast,
                (_, true, _, true) => WindowEdge.SouthEast,
                (true, _, _, _) => WindowEdge.West,
                (_, true, _, _) => WindowEdge.East,
                (_, _, true, _) => WindowEdge.North,
                (_, _, _, true) => WindowEdge.South,
                _ => null
            };
            if (edge is { } resizeEdge)
            {
                window.BeginResizeDrag(resizeEdge, e);
                e.Handled = true;
            }
        }, RoutingStrategies.Tunnel);
        return shell;
    }

    private static Button Dot(string color, string label, string icon, Action action)
    {
        var glyph = StudioIcon.Create(icon, 9, StudioTheme.Brush("#7A101928"));
        glyph.Opacity = 0;
        var button = new Button
        {
            Width = 13, Height = 13, MinWidth = 13, MinHeight = 13, Padding = new Thickness(0),
            CornerRadius = new CornerRadius(7), Background = StudioTheme.Brush(color),
            BorderBrush = StudioTheme.Brush("#24000000"), BorderThickness = new Thickness(1),
            HorizontalContentAlignment = HorizontalAlignment.Center, VerticalContentAlignment = VerticalAlignment.Center,
            Content = glyph
        };
        AutomationProperties.SetName(button, label);
        ToolTip.SetTip(button, label);
        button.PointerEntered += (_, _) => glyph.Opacity = 1;
        button.PointerExited += (_, _) => glyph.Opacity = 0;
        button.Click += (_, _) => action();
        return button;
    }

    private static void ToggleMaximize(Window window) =>
        window.WindowState = window.WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;
}
