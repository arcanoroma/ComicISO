using Avalonia;
using Avalonia.Automation;
using ComicISO.UI;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform.Storage;
using ComicISO.Format;
using ComicISO.Format.Models;
using ComicISO.Rendering;
using SkiaSharp;
using LayoutVerticalAlignment = Avalonia.Layout.VerticalAlignment;
using ComicRenderOptions = ComicISO.Rendering.RenderOptions;

namespace ComicISO.Reader.Core;

/// <summary>
/// Cross-platform ComicISO Reader view (works on Desktop, Android, iOS, and Browser).
/// </summary>
public sealed class ReaderView : UserControl
{
    private readonly ComicPageRenderer _renderer = new();
    private readonly Image _pageImage;
    private readonly ComboBox _languageCombo;
    private readonly TextBlock _titleText;
    private readonly TextBlock _pageStatusText;
    private readonly Slider _fontScaleSlider;
    private readonly MenuItem _outlinesMenuItem;
    private readonly ScrollViewer _pageViewport;
    private readonly PageWheelNavigator _pageWheelNavigator;
    private readonly Button _fitButton;
    private bool _fitToPage = true;
    private double _zoomFactor = 1;

    private ComicArchiveReader? _archiveReader;
    private int _currentPageIndex;
    private string _currentLanguage = string.Empty;
    private bool _suppressSelectionEvents;
    private long _loadSerial;
    private readonly Cursor _waitingCursor = new(StandardCursorType.Wait);

    public ReaderView(string? initialFilePath = null)
    {
        Focusable = true;
        Background = Brushes.Transparent;

        var openButton = new Button { Content = StudioIcon.Label("folder-open", "Apri fumetto", Brushes.White) };
        openButton.Classes.Add("primary");
        openButton.Click += async (_, _) => await OpenFileAsync();
        var demoButton = new Button { Content = "Demo" };
        demoButton.Classes.Add("quiet");
        demoButton.Click += (_, _) => LoadDemo();

        _languageCombo = new ComboBox { MinWidth = 138, PlaceholderText = "Lingua" };
        ToolTip.SetTip(_languageCombo, "Lingua di lettura");
        _languageCombo.SelectionChanged += (_, _) =>
        {
            if (!_suppressSelectionEvents && _languageCombo.SelectedItem is LanguageEntry language)
            {
                _currentLanguage = language.Code;
                RenderCurrentPage();
            }
        };
        _fontScaleSlider = new Slider { Minimum = .7, Maximum = 1.5, Value = 1, Width = 94, VerticalAlignment = LayoutVerticalAlignment.Center };
        ToolTip.SetTip(_fontScaleSlider, "Dimensione del testo tradotto; la tavola originale resta invariata");
        _fontScaleSlider.PropertyChanged += (_, e) => { if (e.Property == RangeBase.ValueProperty) RenderCurrentPage(); };
        _outlinesMenuItem = new MenuItem { Header = "Mostra contorni", ToggleType = MenuItemToggleType.CheckBox };
        _outlinesMenuItem.Click += (_, _) => RenderCurrentPage();
        var textDemo = new MenuItem { Header = "Demo multilingua" };
        textDemo.Click += (_, _) => LoadTextDemo();
        var more = new Button { Content = StudioIcon.Create("ellipsis"), Width = 36, Padding = new Thickness(8) };
        more.Classes.Add("quiet");
        AutomationProperties.SetName(more, "Altre opzioni di lettura");
        var menu = new ContextMenu { Items = { textDemo, new Separator(), _outlinesMenuItem } };
        more.Click += (_, _) => menu.Open(more);

        _titleText = new TextBlock
        {
            FontSize = 18, FontWeight = FontWeight.SemiBold, Foreground = StudioTheme.Text,
            TextTrimming = TextTrimming.CharacterEllipsis, MaxLines = 1
        };
        var titleStack = new StackPanel { Spacing = 6, VerticalAlignment = LayoutVerticalAlignment.Center, Children = { StudioTheme.Eyebrow("IL TUO FUMETTO"), _titleText } };
        var actions = new StackPanel
        {
            Orientation = Orientation.Horizontal, Spacing = 9, VerticalAlignment = LayoutVerticalAlignment.Center,
            Children = { openButton, demoButton, _languageCombo, more }
        };
        var header = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto"), RowDefinitions = new RowDefinitions("Auto,Auto"), ColumnSpacing = 20 };
        header.Children.Add(titleStack);
        Grid.SetColumn(actions, 1);
        header.Children.Add(actions);
        var headerFrame = StudioTheme.PanelFrame(header, new Thickness(0, 0, 0, 16));
        headerFrame.Padding = new Thickness(20, 17);

        _pageImage = new Image { Stretch = Stretch.Uniform, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = LayoutVerticalAlignment.Center };
        _pageViewport = new ScrollViewer
        {
            HorizontalScrollBarVisibility = ScrollBarVisibility.Auto,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            HorizontalContentAlignment = HorizontalAlignment.Center,
            VerticalContentAlignment = LayoutVerticalAlignment.Center,
            Content = new Border { Padding = new Thickness(28), Child = _pageImage }
        };
        _pageViewport.SizeChanged += (_, _) => UpdateDisplaySize();
        _pageWheelNavigator = new PageWheelNavigator(_pageViewport, CanTurnPage, direction => Navigate(direction, fromWheel: true));
        _pageViewport.AddHandler(PointerWheelChangedEvent, OnZoomWheel, Avalonia.Interactivity.RoutingStrategies.Tunnel, handledEventsToo: true);
        var viewerFrame = StudioTheme.PanelFrame(new Grid { Children = { _pageViewport, _pageWheelNavigator.Hint } });
        viewerFrame.Background = StudioTheme.Gradient("#0B1422", "#0C111D", "#171329");

        _pageStatusText = new TextBlock { Foreground = StudioTheme.Text, FontSize = 13, FontWeight = FontWeight.Medium };
        var pageBadge = new StackPanel { Spacing = 4, VerticalAlignment = LayoutVerticalAlignment.Center, Children = { StudioTheme.Eyebrow("PAGINA"), _pageStatusText } };
        var prev = IconButton("chevron-left", "Pagina precedente");
        var next = IconButton("chevron-right", "Pagina successiva");
        prev.Click += (_, _) => Navigate(-1);
        next.Click += (_, _) => Navigate(1);
        _fitButton = IconButton("expand", "Adatta pagina / tutta larghezza");
        _fitButton.Classes.Add("active");
        _fitButton.Click += (_, _) =>
        {
            _fitToPage = !_fitToPage;
            _zoomFactor = 1;
            _fitButton.Classes.Set("active", _fitToPage);
            UpdateDisplaySize();
        };
        var navigation = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Children = { prev, _fitButton, next } };
        var textSettings = new StackPanel
        {
            Orientation = Orientation.Horizontal, Spacing = 12, HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = LayoutVerticalAlignment.Center,
            Children = { new TextBlock { Text = "Testo", FontSize = 11, Foreground = StudioTheme.Secondary, VerticalAlignment = LayoutVerticalAlignment.Center }, _fontScaleSlider }
        };
        var footer = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto,*"), Margin = new Thickness(7, 16, 7, 0) };
        footer.Children.Add(pageBadge);
        Grid.SetColumn(navigation, 1);
        footer.Children.Add(navigation);
        Grid.SetColumn(textSettings, 2);
        footer.Children.Add(textSettings);
        var root = new Grid { RowDefinitions = new RowDefinitions("Auto,*,Auto"), Margin = new Thickness(22) };
        root.Children.Add(headerFrame);
        Grid.SetRow(viewerFrame, 1);
        root.Children.Add(viewerFrame);
        Grid.SetRow(footer, 2);
        root.Children.Add(footer);
        Content = root;
        SizeChanged += (_, _) =>
        {
            var narrow = Bounds.Width < 830;
            Grid.SetColumn(actions, narrow ? 0 : 1);
            Grid.SetRow(actions, narrow ? 1 : 0);
            actions.Margin = narrow ? new Thickness(0, 15, 0, 0) : new Thickness(0);
        };
        DetachedFromVisualTree += (_, _) => { _loadSerial++; _pageWheelNavigator.Dispose(); _archiveReader?.Dispose(); };
        KeyDown += async (_, e) =>
        {
            var rtl = _archiveReader?.Manifest.Metadata.ReadingDirection == ReadingDirection.Rtl;
            if (e.Key == Key.PageDown) Navigate(1);
            else if (e.Key == Key.PageUp) Navigate(-1);
            else if (e.Key == Key.Right) Navigate(rtl ? -1 : 1);
            else if (e.Key == Key.Left) Navigate(rtl ? 1 : -1);
            else if (e.Key == Key.O && e.KeyModifiers.HasFlag(KeyModifiers.Control)) await OpenFileAsync();
        };
        if (!string.IsNullOrWhiteSpace(initialFilePath) && File.Exists(initialFilePath))
            AttachedToVisualTree += async (_, _) => await LoadFileAsync(initialFilePath);
        else
            LoadDemo();
    }

    private static Button IconButton(string icon, string label)
    {
        var button = new Button { Content = StudioIcon.Create(icon), Width = 38, Height = 36, Padding = new Thickness(9) };
        AutomationProperties.SetName(button, label);
        ToolTip.SetTip(button, label);
        return button;
    }

    private bool CanTurnPage(int direction) => _archiveReader is not null &&
        _currentPageIndex + direction >= 0 && _currentPageIndex + direction < _archiveReader.Manifest.Pages.Count;

    private void UpdateDisplaySize()
    {
        if (_archiveReader is null || _archiveReader.Manifest.Pages.Count == 0 || _pageViewport.Bounds.Width < 1 || _pageViewport.Bounds.Height < 1)
            return;
        var page = _archiveReader.Manifest.Pages[_currentPageIndex];
        var ratio = (double)Math.Max(1, page.Width) / Math.Max(1, page.Height);
        var availableWidth = Math.Max(120, _pageViewport.Bounds.Width - 64);
        var availableHeight = Math.Max(120, _pageViewport.Bounds.Height - 64);
        var width = _fitToPage ? Math.Min(availableWidth, availableHeight * ratio) : availableWidth;
        _pageImage.Width = width * _zoomFactor;
        _pageImage.Height = width * _zoomFactor / ratio;
    }

    private void OnZoomWheel(object? sender, PointerWheelEventArgs e)
    {
        if ((e.KeyModifiers & (KeyModifiers.Control | KeyModifiers.Meta)) == 0 || e.Delta.Y == 0)
            return;
        var old = _zoomFactor;
        _zoomFactor = Math.Clamp(old * Math.Pow(1.15, Math.Clamp(e.Delta.Y, -3, 3)), .35, 6);
        var pointer = e.GetPosition(_pageViewport);
        var offset = _pageViewport.Offset;
        UpdateDisplaySize();
        _pageViewport.UpdateLayout();
        var scale = _zoomFactor / old;
        _pageViewport.Offset = new Vector(Math.Max(0, (offset.X + pointer.X) * scale - pointer.X), Math.Max(0, (offset.Y + pointer.Y) * scale - pointer.Y));
        ToolTip.SetTip(_fitButton, $"Adatta pagina / tutta larghezza · zoom {Math.Round(_zoomFactor * 100)}% · Ctrl + rotella");
        e.Handled = true;
    }

    public void LoadFile(string filePath)
    {
        var reader = ReaderDocument.Open(filePath);
        SetArchiveReader(reader);
    }

    public void LoadDemo()
    {
        _loadSerial++;
        Cursor = null;
        var stream = DemoComicBuilder.BuildDemoStream();
        var reader = ComicArchiveReader.Open(stream, leaveOpen: false);
        SetArchiveReader(reader);
    }

    public void LoadTextDemo()
    {
        _loadSerial++;
        Cursor = null;
        var stream = DemoComicBuilder.BuildTextDemoStream();
        var reader = ComicArchiveReader.Open(stream, leaveOpen: false);
        SetArchiveReader(reader);
    }

    private async Task OpenFileAsync()
    {
        var topLevel = TopLevel.GetTopLevel(this);
        if (topLevel?.StorageProvider is null)
            return;

        var files = await topLevel.StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = "Apri CISO, CBZ, CBR o PDF",
            AllowMultiple = false,
            FileTypeFilter =
            [
                new FilePickerFileType("Fumetti e PDF") { Patterns = ["*.ciso", "*.cbz", "*.cbr", "*.pdf"] },
                new FilePickerFileType("ComicISO") { Patterns = ["*.ciso"] },
                new FilePickerFileType("CBZ / CBR") { Patterns = ["*.cbz", "*.cbr"] },
                new FilePickerFileType("PDF") { Patterns = ["*.pdf"] },
                FilePickerFileTypes.All
            ]
        });

        if (files.Count == 0)
            return;

        await using var sourceStream = await files[0].OpenReadAsync();
        await LoadDocumentAsync(() => ReaderDocument.Open(sourceStream, files[0].Name));
    }

    private Task LoadFileAsync(string path) => LoadDocumentAsync(() => ReaderDocument.Open(path));

    private async Task LoadDocumentAsync(Func<ComicArchiveReader> open)
    {
        var serial = ++_loadSerial;
        Cursor = _waitingCursor;
        _pageStatusText.Text = "Apertura…";
        try
        {
            var reader = await Task.Run(open);
            if (serial != _loadSerial) { reader.Dispose(); return; }
            SetArchiveReader(reader);
            ToolTip.SetTip(_pageStatusText, null);
        }
        catch (Exception ex)
        {
            if (serial != _loadSerial) return;
            _pageStatusText.Text = "Apertura non riuscita";
            ToolTip.SetTip(_pageStatusText, ex.Message);
        }
        finally { if (serial == _loadSerial) Cursor = null; }
    }

    private void SetArchiveReader(ComicArchiveReader reader)
    {
        _archiveReader?.Dispose();
        _archiveReader = reader;
        _currentPageIndex = 0;
        _pageWheelNavigator.Reset();
        _pageViewport.Offset = default;

        _titleText.Text = string.IsNullOrWhiteSpace(reader.Manifest.Metadata.Title)
            ? "Untitled Comic"
            : reader.Manifest.Metadata.Title;

        _suppressSelectionEvents = true;
        try
        {
            _languageCombo.ItemsSource = reader.Manifest.Languages;
            _languageCombo.ItemTemplate = new Avalonia.Controls.Templates.FuncDataTemplate<LanguageEntry>((language, _) => new TextBlock { Text = language?.Name });

            var defaultLang = reader.Manifest.Languages.FirstOrDefault(
                                  l => string.Equals(l.Code, reader.Manifest.Metadata.DefaultLanguage, StringComparison.OrdinalIgnoreCase))
                              ?? reader.Manifest.Languages.FirstOrDefault();

            _languageCombo.SelectedItem = defaultLang;
            _currentLanguage = defaultLang?.Code ?? string.Empty;
        }
        finally
        {
            _suppressSelectionEvents = false;
        }

        RenderCurrentPage();
    }

    private void Navigate(int delta, bool fromWheel = false)
    {
        if (_archiveReader is null || _archiveReader.Manifest.Pages.Count == 0)
            return;

        var next = Math.Clamp(_currentPageIndex + delta, 0, _archiveReader.Manifest.Pages.Count - 1);
        if (next == _currentPageIndex)
            return;

        _currentPageIndex = next;
        _pageWheelNavigator.Reset();
        RenderCurrentPage();
        if (!fromWheel) _pageViewport.Offset = default;
    }

    private void RenderCurrentPage()
    {
        if (_archiveReader is null || _archiveReader.Manifest.Pages.Count == 0)
        {
            _pageStatusText.Text = "No pages";
            return;
        }

        var page = _archiveReader.Manifest.Pages[_currentPageIndex];
        _pageStatusText.Text = $"{_currentPageIndex + 1} / {_archiveReader.Manifest.Pages.Count}";

        var options = new ComicRenderOptions
        {
            FontScale = _fontScaleSlider.Value,
            ShowRegionOutlines = _outlinesMenuItem.IsChecked
        };

        using var skBitmap = _renderer.RenderPageToBitmap(_archiveReader, page.Id, _currentLanguage, targetWidth: 1100, options: options);
        using var skImage = SKImage.FromBitmap(skBitmap);
        using var pngData = skImage.Encode(SKEncodedImageFormat.Png, 100);
        using var pngStream = new MemoryStream(pngData.ToArray());

        var previous = _pageImage.Source as IDisposable;
        _pageImage.Source = new Bitmap(pngStream);
        previous?.Dispose();
        UpdateDisplaySize();
    }
}
