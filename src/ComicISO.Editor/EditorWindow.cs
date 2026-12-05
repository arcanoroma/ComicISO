using System.Collections.ObjectModel;
using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Controls.Templates;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using ComicISO.UI;
using ComicISO.AI;
using ComicISO.Demo;
using ComicISO.Format;
using ComicISO.Format.Models;
using ComicISO.Import;
using ComicISO.Rendering;
using SkiaSharp;
using ComicRenderOptions = ComicISO.Rendering.RenderOptions;
using LayoutVerticalAlignment = Avalonia.Layout.VerticalAlignment;

namespace ComicISO.Editor;

public enum EditorOperationPhase { None, TracingContour, RunningOcr, Translating }

public enum EditorTool
{
    MagicWand,
    PenTool
}

public sealed class EditorWindow : Window
{
    private readonly ComicPageRenderer _renderer = new();
    private readonly IOcrProvider _ocrProvider = new TesseractOcrProvider();
    private readonly IPointBubbleSegmenter _pointSegmenter = new SmartBubbleSegmenter();
    private readonly SemaphoreSlim _operationGate = new(1, 1);

    // Menu & Photoshop-style square icon toolbar
    private readonly MenuItem _languageMenu;
    private readonly Button _magicWandBtn;
    private readonly Button _penToolBtn;
    private readonly ToggleButton _toggleTextBtn;
    private readonly ToggleButton _toggleBordersBtn;

    // Navigation & Canvas
    private readonly ListBox _pagesList;
    private readonly PageCardDragDrop _pageCardDragDrop;
    private readonly ListBox _regionsList;
    private readonly TextBlock _activeLangBadge;
    private readonly TextBlock _statusText;
    private readonly ProgressBar _progressBar;
    private readonly Image _canvasImage;
    private readonly Grid _canvasHost;
    private readonly ScrollViewer _canvasViewport;
    private readonly PageWheelNavigator _pageWheelNavigator;
    private readonly RegionOverlayControl _regionOverlay;
    private readonly Slider _zoomSlider;
    private readonly Button _zoomResetBtn;

    private double _baseCanvasWidth = 800;
    private double _baseCanvasHeight = 1100;
    private double _zoomFactor = 1.0;

    private readonly ObservableCollection<PageCardItem> _pageCards = [];

    // Right Inspector controls (focused exclusively on Contours + Localized Text)
    private readonly ComboBox _regionLangCombo;
    private readonly ComboBox _regionTypeCombo;
    private readonly Slider _fontSizeSlider;
    private readonly TextBox _fontSizeBox;
    private readonly Slider _rotationSlider;
    private readonly TextBox _rotationBox;
    private readonly CheckBox _autoFitCheck;
    private readonly TextBlock _regionTextLabel;
    private readonly TextBox _regionTextBox;
    private readonly Button _translateBubbleBtn;
    private readonly Button _ocrBtn;
    private readonly Button _refreshBackgroundBtn;
    private readonly Button _deleteRegionBtn;

    // Document & non-destructive editing state
    private ComicPackage _package = CreateBlankPackage();
    private Dictionary<string, byte[]> _originalPages = new(StringComparer.OrdinalIgnoreCase);
    private Dictionary<string, string> _regionDisplayLanguages = new(StringComparer.OrdinalIgnoreCase);
    private Dictionary<RegionType, string> _typeFontPresets = EditorSessionManager.CreateDefaultTypeFontPresets();
    private Dictionary<string, Dictionary<RegionType, string>> _languageFontPresets = new(StringComparer.OrdinalIgnoreCase);
    private TranslationSettings _translationSettings = ComicTranslator.LoadSettings();
    private bool _autoTranslateNewBubbles = false; // Language tags below each bubble translate on-click cleanly!

    private int _currentPageIndex;
    private string _currentLanguage = "it";
    private TextRegion? _selectedRegion;
    private EditorTool _currentTool = EditorTool.MagicWand;
    private bool _suppressUiEvents;
    private bool _allowClose;
    private readonly string? _initialCliPath;

    // Pen Tool (Polygon + Cubic Bézier) state
    private readonly List<PenAnchor> _penAnchors = [];
    private bool _isDraggingPenHandle;

    private static readonly IBrush ActiveToolBrush = StudioTheme.AccentGradient;
    private static readonly IBrush IdleToolBrush = new SolidColorBrush(Color.Parse("#1C2940"));
    private static readonly IBrush ActiveBorderBrush = new SolidColorBrush(Color.Parse("#8BB5F9"));
    private static readonly IBrush IdleBorderBrush = new SolidColorBrush(Color.Parse("#34445E"));
    private static readonly IBrush ActiveIconForeground = Brushes.White;
    private static readonly IBrush IdleIconForeground = new SolidColorBrush(Color.Parse("#ADBEDB"));

    private readonly Cursor _magicWandCursor = EditorIcons.CreateMagicWandCursor();
    private readonly Cursor _crossCursor = new(StandardCursorType.Cross);
    private readonly Cursor _arrowCursor = new(StandardCursorType.Arrow);
    private readonly Cursor _waitCursor = new(StandardCursorType.Wait);
    private EditorOperationPhase _pointerPhase;

    public EditorWindow(string? initialPath = null)
    {
        _initialCliPath = initialPath;

        Title = "ComicISO Editor";
        Width = 1500;
        Height = 960;
        MinWidth = 1120;
        MinHeight = 760;
        Background = new SolidColorBrush(Color.Parse("#101725"));

        // --- TOP MENU BAR (File / Language / Presets) ---
        var fileNewItem = new MenuItem { Header = "_New Project..." };
        fileNewItem.Click += async (_, _) => await StartNewProjectInteractiveAsync();

        var fileDemoItem = new MenuItem { Header = "Open _Demo" };
        fileDemoItem.Click += async (_, _) => await LoadDemoAsync();

        var fileImportItem = new MenuItem { Header = "_Import (CBZ / CBR / PDF / Images)..." };
        fileImportItem.Click += async (_, _) => await ImportSourceAsync();

        var fileOpenItem = new MenuItem { Header = "_Open .ciso..." };
        fileOpenItem.Click += async (_, _) => await OpenCisoAsync();

        var fileSaveItem = new MenuItem { Header = "_Save .ciso..." };
        fileSaveItem.Click += async (_, _) => await SaveCisoAsync();

        var fileExitItem = new MenuItem { Header = "E_xit" };
        fileExitItem.Click += (_, _) => Close();

        var fileMenu = new MenuItem
        {
            Header = "_File",
            Items =
            {
                fileNewItem,
                fileDemoItem,
                new Separator(),
                fileImportItem,
                fileOpenItem,
                fileSaveItem,
                new Separator(),
                fileExitItem
            }
        };

        _languageMenu = new MenuItem { Header = "_Language" };

        var mainMenu = new Menu
        {
            Background = new SolidColorBrush(Color.Parse("#101725")),
            Items = { fileMenu, _languageMenu }
        };

        _activeLangBadge = new TextBlock
        {
            VerticalAlignment = LayoutVerticalAlignment.Center,
            Foreground = new SolidColorBrush(Color.Parse("#7DDDEE")),
            FontSize = 12,
            FontWeight = FontWeight.SemiBold,
            Margin = new Thickness(0, 0, 14, 0)
        };

        var menuDock = new DockPanel
        {
            Background = new SolidColorBrush(Color.Parse("#101725"))
        };
        DockPanel.SetDock(_activeLangBadge, Dock.Right);
        menuDock.Children.Add(_activeLangBadge);
        menuDock.Children.Add(mainMenu);

        // --- PHOTOSHOP-STYLE LEFT SQUARE ICON TOOLBAR ---
        _magicWandBtn = CreateSquareToolButton(
            EditorIcons.MagicWand,
            "Magic Wand — Click inside a bubble to trace its contour and transcribe the original text; click a contour to select it",
            () => SetActiveTool(EditorTool.MagicWand));

        _penToolBtn = CreateSquareToolButton(
            EditorIcons.PenTool,
            "Pen Tool — Click for sharp polygon corners, click & drag for Bézier curves (click first point or Enter to close)",
            () => SetActiveTool(EditorTool.PenTool));

        _toggleTextBtn = CreateSquareToggleButton(
            EditorIcons.TextVisible,
            "Show / Hide Translations — Compare translated bubbles with the original artwork");
        _toggleTextBtn.IsCheckedChanged += (_, _) =>
        {
            UpdateToolButtonHighlights();
            RenderCurrentPage();
        };

        _toggleBordersBtn = CreateSquareToggleButton(
            EditorIcons.BordersVisible,
            "Hide / Show Contour Borders — Toggle animated marching-ants outlines");
        _toggleBordersBtn.IsCheckedChanged += (_, _) =>
        {
            UpdateToolButtonHighlights();
            RenderCurrentPage();
        };

        var toolStrip = new Border
        {
            Width = 62,
            Background = new SolidColorBrush(Color.Parse("#C9141E30")),
            BorderBrush = new SolidColorBrush(Color.Parse("#29374D")),
            BorderThickness = new Thickness(1),
            Padding = new Thickness(9, 14),
            CornerRadius = new CornerRadius(14),
            Margin = new Thickness(10, 12, 10, 12),
            Child = new StackPanel
            {
                Spacing = 8,
                HorizontalAlignment = HorizontalAlignment.Center,
                Children =
                {
                    _magicWandBtn,
                    _penToolBtn,
                    new Separator { Margin = new Thickness(4, 4) },
                    _toggleTextBtn,
                    _toggleBordersBtn
                }
            }
        };

        // --- LEFT SIDEBAR (PAGE PREVIEW CARDS + REGIONS ID->TEXT) ---
        _pagesList = new ListBox
        {
            Background = new SolidColorBrush(Color.Parse("#DE141C2C")),
            ItemTemplate = new FuncDataTemplate<PageCardItem>((item, _) =>
            {
                if (item is null)
                    return new Control();

                var thumbBorder = new Border
                {
                    Background = new SolidColorBrush(Color.Parse("#101827")),
                    BorderBrush = new SolidColorBrush(Color.Parse("#354562")),
                    BorderThickness = new Thickness(1),
                    CornerRadius = new CornerRadius(6),
                    Padding = new Thickness(3),
                    HorizontalAlignment = HorizontalAlignment.Center,
                    Child = new Image
                    {
                        Source = item.Thumbnail,
                        MaxWidth = 148,
                        MaxHeight = 128,
                        Stretch = Stretch.Uniform
                    }
                };

                var label = new TextBlock
                {
                    FontSize = 11,
                    FontWeight = FontWeight.SemiBold,
                    Foreground = StudioTheme.Secondary,
                    HorizontalAlignment = HorizontalAlignment.Center,
                    Margin = new Thickness(0, 5, 0, 0)
                };

                void UpdatePageNumber() => label.Text = $"Pagina {item.PageNumber}";
                System.ComponentModel.PropertyChangedEventHandler numberChanged = (_, change) =>
                {
                    if (change.PropertyName == nameof(PageCardItem.PageNumber)) UpdatePageNumber();
                };
                UpdatePageNumber();
                label.AttachedToVisualTree += (_, _) => { UpdatePageNumber(); item.PropertyChanged += numberChanged; };
                label.DetachedFromVisualTree += (_, _) => item.PropertyChanged -= numberChanged;

                return new Border
                {
                    Background = new SolidColorBrush(Color.Parse("#1B263B")),
                    BorderBrush = new SolidColorBrush(Color.Parse("#2B3A54")),
                    BorderThickness = new Thickness(1),
                    CornerRadius = new CornerRadius(10),
                    Padding = new Thickness(8),
                    Margin = new Thickness(2, 3),
                    Child = new StackPanel
                    {
                        HorizontalAlignment = HorizontalAlignment.Center,
                        Children = { thumbBorder, label }
                    }
                };
            })
        };
        _pagesList.SelectionChanged += (_, _) =>
        {
            if (_suppressUiEvents) return;
            if (_pagesList.SelectedIndex >= 0 && _pagesList.SelectedIndex < _package.Manifest.Pages.Count)
            {
                _pageWheelNavigator?.Reset();
                if (_canvasViewport is not null) _canvasViewport.Offset = default;
                _currentPageIndex = _pagesList.SelectedIndex;
                _selectedRegion = null;
                ClearPenPath();
                LoadSelectedRegionIntoInspector();
                RenderCurrentPage();
            }
        };

        _regionsList = new ListBox
        {
            Background = new SolidColorBrush(Color.Parse("#101827")),
            BorderBrush = new SolidColorBrush(Color.Parse("#29374D")),
            BorderThickness = new Thickness(0, 0, 0, 1)
        };
        _regionsList.SelectionChanged += (_, _) =>
        {
            if (_suppressUiEvents) return;
            var pageLayout = GetOrCreateCurrentPageLayout();
            if (pageLayout is not null && _regionsList.SelectedIndex >= 0 && _regionsList.SelectedIndex < pageLayout.Regions.Count)
            {
                _selectedRegion = pageLayout.Regions[_regionsList.SelectedIndex];
                LoadSelectedRegionIntoInspector();
                RenderCurrentPage();
            }
        };

        _pageCardDragDrop = new PageCardDragDrop(_pagesList, _pageCards, () => _package, ReorderPage);
        Closed += (_, _) => _pageCardDragDrop.Dispose();
        ToolTip.SetTip(_pagesList, "Drag page cards to change their reading order.");

        // Full-height page cards with an insertion marker above the scrolling list.
        var leftDock = new DockPanel();
        var pagesHeader = CreateSectionHeader("PAGES");
        DockPanel.SetDock(pagesHeader, Dock.Top);
        leftDock.Children.Add(pagesHeader);
        leftDock.Children.Add(new Grid
        {
            ClipToBounds = true,
            Children = { _pagesList, _pageCardDragDrop.Indicator }
        });

        var leftPane = new Border
        {
            Width = 214,
            CornerRadius = new CornerRadius(14),
            Margin = new Thickness(0, 12, 10, 12),
            Background = new SolidColorBrush(Color.Parse("#DE141C2C")),
            BorderBrush = new SolidColorBrush(Color.Parse("#29374D")),
            BorderThickness = new Thickness(1),
            Child = leftDock
        };

        // --- CENTER CANVAS + ANIMATED MARCHING ANTS OVERLAY ---
        _canvasImage = new Image
        {
            Stretch = Stretch.Uniform,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = LayoutVerticalAlignment.Center,
            Cursor = _magicWandCursor
        };
        _canvasImage.PointerPressed += OnCanvasPointerPressed;
        _canvasImage.PointerMoved += OnCanvasPointerMoved;
        _canvasImage.PointerReleased += OnCanvasPointerReleased;

        _regionOverlay = new RegionOverlayControl
        {
            HorizontalAlignment = HorizontalAlignment.Stretch,
            VerticalAlignment = LayoutVerticalAlignment.Stretch,
            HasTextForLanguage = (regionId, langCode) =>
                _package.Locales.TryGetValue(langCode, out var loc) &&
                loc.Entries.Any(e => string.Equals(e.RegionId, regionId, StringComparison.OrdinalIgnoreCase) && !string.IsNullOrWhiteSpace(e.Content)),
            GetDisplayedLanguage = regionId =>
                _regionDisplayLanguages.TryGetValue(regionId, out var lang) ? lang : _currentLanguage
        };

        _canvasHost = new Grid
        {
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = LayoutVerticalAlignment.Center,
            Children = { _canvasImage, _regionOverlay }
        };

        _canvasViewport = new ScrollViewer
        {
            HorizontalScrollBarVisibility = ScrollBarVisibility.Auto,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            Content = new Border
            {
                Padding = new Thickness(24),
                Child = _canvasHost
            }
        };
        _canvasViewport.AddHandler(PointerWheelChangedEvent, OnCanvasPointerWheelChanged, RoutingStrategies.Tunnel);
        _canvasViewport.SizeChanged += (_, _) => FitCanvasToViewport();
        _pageWheelNavigator = new PageWheelNavigator(_canvasViewport,
            direction => _currentPageIndex + direction >= 0 && _currentPageIndex + direction < _package.Manifest.Pages.Count,
            direction =>
            {
                _pagesList.SelectedIndex = _currentPageIndex + direction;
                _pagesList.ScrollIntoView(_pagesList.SelectedItem!);
            });
        Closed += (_, _) => _pageWheelNavigator.Dispose();
        var centerPane = StudioTheme.PanelFrame(new Grid { Children = { _canvasViewport, _pageWheelNavigator.Hint } }, new Thickness(0, 12, 0, 12));
        centerPane.Background = StudioTheme.Gradient("#0C1626", "#0C111D", "#171329");

        // --- RIGHT INSPECTOR (PAGE CONTOURS + SELECTED LOCALIZED TEXT ONLY) ---
        _regionLangCombo = new ComboBox { HorizontalAlignment = HorizontalAlignment.Stretch };
        _regionLangCombo.SelectionChanged += async (_, _) =>
        {
            if (_suppressUiEvents || _selectedRegion is null) return;
            if (_regionLangCombo.SelectedItem is LanguageEntry lang)
                await HandleLanguageTagClickAsync(_selectedRegion, lang.Code, _regionOverlay.PointerPosition ?? new Point(0, 0));
        };

        _regionTypeCombo = new ComboBox { ItemsSource = Enum.GetValues<RegionType>(), HorizontalAlignment = HorizontalAlignment.Stretch };
        _regionTypeCombo.SelectionChanged += (_, _) =>
        {
            if (_suppressUiEvents || _selectedRegion is null) return;
            if (_regionTypeCombo.SelectedItem is RegionType rt)
            {
                _selectedRegion.Type = rt;
                ApplyTypePresetToRegion(_selectedRegion, clearFontOverride: true);
                LoadSelectedRegionIntoInspector();
                RenderCurrentPage();
            }
        };

        _fontSizeSlider = new Slider { Minimum = 0, Maximum = 200, Value = 0, VerticalAlignment = LayoutVerticalAlignment.Center };
        _fontSizeBox = new TextBox { Width = 58, Text = "0", VerticalAlignment = LayoutVerticalAlignment.Center };
        _fontSizeSlider.PropertyChanged += (_, e) =>
        {
            if (e.Property != RangeBase.ValueProperty || _suppressUiEvents || _selectedRegion is null) return;
            var rounded = Math.Round(_fontSizeSlider.Value);
            _suppressUiEvents = true;
            try { _fontSizeBox.Text = rounded.ToString(CultureInfo.InvariantCulture); }
            finally { _suppressUiEvents = false; }

            GetOrCreateLocaleEntry(_selectedRegion.Id).FontSize = rounded > 0 ? rounded : null;
            RenderCurrentPage();
        };
        _fontSizeBox.TextChanged += (_, _) =>
        {
            if (_suppressUiEvents || _selectedRegion is null) return;
            if (!double.TryParse(_fontSizeBox.Text, NumberStyles.Float, CultureInfo.InvariantCulture, out var val)) return;
            val = Math.Max(0, val);
            _suppressUiEvents = true;
            try { _fontSizeSlider.Value = Math.Clamp(val, _fontSizeSlider.Minimum, _fontSizeSlider.Maximum); }
            finally { _suppressUiEvents = false; }

            GetOrCreateLocaleEntry(_selectedRegion.Id).FontSize = val > 0 ? val : null;
            RenderCurrentPage();
        };

        var fontSizeRow = new DockPanel { LastChildFill = true };
        DockPanel.SetDock(_fontSizeBox, Dock.Right);
        _fontSizeBox.Margin = new Thickness(8, 0, 0, 0);
        fontSizeRow.Children.Add(_fontSizeBox);
        fontSizeRow.Children.Add(_fontSizeSlider);

        _rotationSlider = new Slider { Minimum = -180, Maximum = 180, Value = 0, VerticalAlignment = LayoutVerticalAlignment.Center };
        _rotationBox = new TextBox { Width = 58, Text = "0", VerticalAlignment = LayoutVerticalAlignment.Center };
        _rotationSlider.PropertyChanged += (_, e) =>
        {
            if (e.Property != RangeBase.ValueProperty || _suppressUiEvents || _selectedRegion is null) return;
            var rounded = Math.Round(_rotationSlider.Value);
            _suppressUiEvents = true;
            try { _rotationBox.Text = rounded.ToString(CultureInfo.InvariantCulture); }
            finally { _suppressUiEvents = false; }

            _selectedRegion.Rotation = rounded;
            RenderCurrentPage();
        };
        _rotationBox.TextChanged += (_, _) =>
        {
            if (_suppressUiEvents || _selectedRegion is null) return;
            if (!double.TryParse(_rotationBox.Text, NumberStyles.Float, CultureInfo.InvariantCulture, out var val)) return;
            val = Math.Clamp(val, -180, 180);
            _suppressUiEvents = true;
            try { _rotationSlider.Value = val; }
            finally { _suppressUiEvents = false; }

            _selectedRegion.Rotation = val;
            RenderCurrentPage();
        };

        var rotationRow = new DockPanel { LastChildFill = true };
        DockPanel.SetDock(_rotationBox, Dock.Right);
        _rotationBox.Margin = new Thickness(8, 0, 0, 0);
        rotationRow.Children.Add(_rotationBox);
        rotationRow.Children.Add(_rotationSlider);

        _autoFitCheck = new CheckBox { Content = "Auto-fit text in bubble", IsChecked = true };
        _autoFitCheck.IsCheckedChanged += (_, _) =>
        {
            if (_suppressUiEvents || _selectedRegion is null) return;
            _selectedRegion.AutoFit = _autoFitCheck.IsChecked == true;
            RenderCurrentPage();
        };

        _regionTextBox = new TextBox
        {
            AcceptsReturn = true,
            TextWrapping = TextWrapping.Wrap,
            Height = 130,
            PlaceholderText = "Dialogue text (supports <b>bold</b>, <i>italic</i>)..."
        };
        _regionTextBox.TextChanged += (_, _) =>
        {
            if (_suppressUiEvents || _selectedRegion is null) return;
            SetRegionText(_selectedRegion.Id, _regionTextBox.Text ?? string.Empty);
            RefreshRegionsList();
            RenderCurrentPage();
        };

        _translateBubbleBtn = new Button { Content = "Translate Selected Bubble", HorizontalAlignment = HorizontalAlignment.Stretch };
        _translateBubbleBtn.Click += async (_, _) => await TranslateSelectedBubbleAsync();

        _ocrBtn = new Button { Content = "Read Original Text (OCR)", HorizontalAlignment = HorizontalAlignment.Stretch };
        _ocrBtn.Click += async (_, _) => await TranscribeSelectedBubbleAsync();

        _refreshBackgroundBtn = new Button { Content = "Resample Translation Fill", HorizontalAlignment = HorizontalAlignment.Stretch };
        _refreshBackgroundBtn.Click += (_, _) => RefreshSelectedBubbleBackground();

        _deleteRegionBtn = new Button { Content = "Delete Contour", HorizontalAlignment = HorizontalAlignment.Stretch };
        _translateBubbleBtn.Classes.Add("primary");
        _deleteRegionBtn.Classes.Add("danger");
        _deleteRegionBtn.Click += async (_, _) => await DeleteSelectedRegionAsync();

        _regionTextLabel = new TextBlock { Text = "Text", FontSize = 12, Foreground = StudioTheme.Secondary };
        var inspectorStack = new StackPanel
        {
            Spacing = 8,
            Margin = new Thickness(16),
            Children =
            {
                new TextBlock { Text = "Language", FontSize = 12, Foreground = StudioTheme.Secondary },
                _regionLangCombo,
                new TextBlock { Text = "Text style", FontSize = 12, Foreground = StudioTheme.Secondary },
                _regionTypeCombo,
                new TextBlock { Text = "Font size · 0 = automatic", FontSize = 12, Foreground = StudioTheme.Secondary },
                fontSizeRow,
                new TextBlock { Text = "Rotation (°)", FontSize = 12, Foreground = StudioTheme.Secondary },
                rotationRow,
                _autoFitCheck,
                _regionTextLabel,
                _regionTextBox,
                _translateBubbleBtn,
                _ocrBtn,
                _refreshBackgroundBtn,
                _deleteRegionBtn
            }
        };

        // Right pane: Top = Page Contours list (moved from left sidebar!), Bottom = Selected Contour Localized Text Inspector
        var rightGrid = new Grid
        {
            RowDefinitions = new RowDefinitions("Auto,140,*")
        };
        var regionsHeader = CreateSectionHeader("CONTOURS ON PAGE");
        var inspectorScroll = new ScrollViewer { Content = inspectorStack };
        Grid.SetRow(regionsHeader, 0);
        Grid.SetRow(_regionsList, 1);
        Grid.SetRow(inspectorScroll, 2);
        rightGrid.Children.Add(regionsHeader);
        rightGrid.Children.Add(_regionsList);
        rightGrid.Children.Add(inspectorScroll);

        var rightPane = new Border
        {
            Width = 328,
            CornerRadius = new CornerRadius(14),
            Margin = new Thickness(10, 12, 12, 12),
            Background = new SolidColorBrush(Color.Parse("#DE141C2C")),
            BorderBrush = new SolidColorBrush(Color.Parse("#29374D")),
            BorderThickness = new Thickness(1),
            Child = rightGrid
        };

        // --- BOTTOM STATUS BAR (ZOOM SLIDER 100% CENTERED + STATUS + PROGRESSBAR) ---
        _zoomSlider = new Slider { Minimum = -100, Maximum = 100, Value = 0, Width = 150, VerticalAlignment = LayoutVerticalAlignment.Center };
        _zoomSlider.PropertyChanged += (_, e) =>
        {
            if (e.Property == RangeBase.ValueProperty)
            {
                _zoomFactor = Math.Pow(4.0, _zoomSlider.Value / 100.0);
                ApplyZoom();
            }
        };

        _zoomResetBtn = new Button { Content = "100%", Padding = new Thickness(6, 2), FontSize = 11, MinWidth = 48, VerticalAlignment = LayoutVerticalAlignment.Center };
        _zoomResetBtn.Click += (_, _) => _zoomSlider.Value = 0;

        var zoomPanel = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 6,
            Margin = new Thickness(0, 0, 16, 0),
            VerticalAlignment = LayoutVerticalAlignment.Center,
            Children =
            {
                new TextBlock { Text = "Zoom:", FontSize = 12, Foreground = StudioTheme.Secondary, VerticalAlignment = LayoutVerticalAlignment.Center },
                _zoomSlider,
                _zoomResetBtn
            }
        };

        _statusText = new TextBlock
        {
            Text = "Ready — import a comic or trace a bubble.",
            TextTrimming = TextTrimming.CharacterEllipsis, MaxLines = 1,
            Foreground = StudioTheme.Secondary,
            FontSize = 12,
            VerticalAlignment = LayoutVerticalAlignment.Center
        };
        _progressBar = new ProgressBar
        {
            Minimum = 0,
            Maximum = 100,
            Value = 0,
            Width = 160,
            Height = 3,
            IsVisible = false,
            VerticalAlignment = LayoutVerticalAlignment.Center,
            Margin = new Thickness(12, 0, 0, 0)
        };

        var statusDock = new DockPanel();
        DockPanel.SetDock(zoomPanel, Dock.Left);
        DockPanel.SetDock(_progressBar, Dock.Right);
        statusDock.Children.Add(zoomPanel);
        statusDock.Children.Add(_progressBar);
        statusDock.Children.Add(_statusText);

        var statusBar = new Border
        {
            Background = new SolidColorBrush(Color.Parse("#101725")),
            Padding = new Thickness(16, 8),
            BorderBrush = StudioTheme.Line, BorderThickness = new Thickness(0, 1, 0, 0),
            Child = statusDock
        };

        // --- ROOT LAYOUT ---
        var root = new DockPanel();
        DockPanel.SetDock(menuDock, Dock.Top);
        DockPanel.SetDock(statusBar, Dock.Bottom);
        DockPanel.SetDock(toolStrip, Dock.Left);
        DockPanel.SetDock(leftPane, Dock.Left);
        DockPanel.SetDock(rightPane, Dock.Right);

        root.Children.Add(menuDock);
        root.Children.Add(statusBar);
        root.Children.Add(toolStrip);
        root.Children.Add(leftPane);
        root.Children.Add(rightPane);
        root.Children.Add(centerPane);

        Content = StudioChrome.Wrap(this, root, "Editor");

        KeyDown += async (_, e) =>
        {
            if (_penAnchors.Count == 0)
                return;

            if (e.Key == Key.Enter && _penAnchors.Count >= 3)
            {
                e.Handled = true;
                await CommitPenPathAsync(_regionOverlay.PointerPosition);
            }
            else if (e.Key == Key.Escape)
            {
                ClearPenPath();
                _statusText.Text = "Pen path cancelled.";
                e.Handled = true;
            }
            else if (e.Key == Key.Back)
            {
                _penAnchors.RemoveAt(_penAnchors.Count - 1);
                SyncPenOverlay();
                e.Handled = true;
            }
        };

        Opened += OnWindowOpenedAsync;
        Closing += OnWindowClosing;

        _pageCardDragDrop.DragFailed += ex => _statusText.Text = $"Page reorder error: {ex.Message}";
        _pagesList.ItemsSource = _pageCards;
        UpdateToolButtonHighlights();
        LoadPackage(_package);
    }

    // --- LIFECYCLE: PENDING SESSION RESUME & CLOSE PROMPT ---

    private async void OnWindowOpenedAsync(object? sender, EventArgs e)
    {
        if (!string.IsNullOrWhiteSpace(_initialCliPath) && File.Exists(_initialCliPath))
        {
            if (_initialCliPath.EndsWith(ComicConstants.FileExtension, StringComparison.OrdinalIgnoreCase))
            {
                using var r = ComicArchiveReader.Open(_initialCliPath);
                LoadPackage(r.ToPackage());
            }
            else
            {
                await ImportPathsAsync([_initialCliPath]);
            }
            return;
        }

        if (!EditorSessionManager.HasPendingSession())
        {
            await LoadDemoAsync();
            return;
        }

        var peek = EditorSessionManager.PeekPendingSessionState();
        if (peek is null)
            return;

        var shouldResume = await EditorDialogs.ShowResumePendingDialogAsync(this, peek);
        if (!shouldResume)
        {
            EditorSessionManager.ClearSession();
            StartNewProject();
            _statusText.Text = "Pending project discarded. Started a fresh project.";
            return;
        }

        SetBusy(true, "Restoring pending project...", indeterminate: true);
        try
        {
            var loaded = await Task.Run(() => EditorSessionManager.LoadSession());
            RestoreLoadedSession(loaded);
            _statusText.Text = $"Resumed '{loaded.Package.Manifest.Metadata.Title}' at page {_currentPageIndex + 1}.";
        }
        catch (Exception ex)
        {
            _statusText.Text = $"Could not restore pending session: {ex.Message}";
        }
        finally
        {
            SetBusy(false);
        }
    }

    private async void OnWindowClosing(object? sender, WindowClosingEventArgs e)
    {
        if (_allowClose)
            return;

        e.Cancel = true;
        var decision = await EditorDialogs.ShowCloseDecisionDialogAsync(this, _package.Manifest.Metadata.Title);

        if (decision == CloseDecision.Cancel)
            return;

        if (decision == CloseDecision.DiscardAndExit)
        {
            EditorSessionManager.ClearSession();
            _allowClose = true;
            Close();
            return;
        }

        if (decision == CloseDecision.KeepPending)
        {
            SetBusy(true, "Saving pending project...", indeterminate: true);
            try
            {
                var state = BuildSessionState();
                await Task.Run(() => EditorSessionManager.SaveSession(_package, _originalPages, state));
            }
            finally
            {
                SetBusy(false);
            }

            _allowClose = true;
            Close();
        }
    }

    private EditorSessionState BuildSessionState() => new()
    {
        Title = _package.Manifest.Metadata.Title,
        CurrentPageIndex = _currentPageIndex,
        CurrentLanguage = _currentLanguage,
        SelectedRegionId = _selectedRegion?.Id,
        ZoomSliderValue = _zoomSlider.Value,
        TypeFontPresets = _typeFontPresets.ToDictionary(kv => kv.Key.ToString(), kv => kv.Value, StringComparer.OrdinalIgnoreCase),
        LanguageFontPresets = _languageFontPresets.ToDictionary(
            kv => kv.Key,
            kv => kv.Value.ToDictionary(inner => inner.Key.ToString(), inner => inner.Value, StringComparer.OrdinalIgnoreCase),
            StringComparer.OrdinalIgnoreCase)
    };

    private void RestoreLoadedSession(LoadedSession loaded)
    {
        _typeFontPresets = EditorSessionManager.CreateDefaultTypeFontPresets();
        foreach (var (key, fontId) in loaded.State.TypeFontPresets)
        {
            if (Enum.TryParse<RegionType>(key, ignoreCase: true, out var rt))
                _typeFontPresets[rt] = fontId;
        }

        _languageFontPresets = new Dictionary<string, Dictionary<RegionType, string>>(StringComparer.OrdinalIgnoreCase);
        foreach (var (langCode, map) in loaded.State.LanguageFontPresets)
        {
            var inner = new Dictionary<RegionType, string>();
            foreach (var (k, v) in map)
            {
                if (Enum.TryParse<RegionType>(k, ignoreCase: true, out var rt))
                    inner[rt] = v;
            }
            if (inner.Count > 0)
                _languageFontPresets[langCode] = inner;
        }

        OriginalTextLayers.RestoreLegacySession(loaded.Package, loaded.OriginalPages, loaded.State.CleanedRegionIds);
        LoadPackage(loaded.Package, loaded.OriginalPages);

        _currentLanguage = string.IsNullOrWhiteSpace(loaded.State.CurrentLanguage)
            ? _package.Manifest.Metadata.DefaultLanguage
            : loaded.State.CurrentLanguage;

        _currentPageIndex = Math.Clamp(loaded.State.CurrentPageIndex, 0, Math.Max(0, _package.Manifest.Pages.Count - 1));

        _suppressUiEvents = true;
        try
        {
            _pagesList.SelectedIndex = _currentPageIndex;
            _zoomSlider.Value = Math.Clamp(loaded.State.ZoomSliderValue, _zoomSlider.Minimum, _zoomSlider.Maximum);
            RebuildLanguageMenu();
        }
        finally
        {
            _suppressUiEvents = false;
        }

        var pageLayout = GetOrCreateCurrentPageLayout();
        _selectedRegion = string.IsNullOrWhiteSpace(loaded.State.SelectedRegionId)
            ? null
            : pageLayout?.Regions.FirstOrDefault(r => string.Equals(r.Id, loaded.State.SelectedRegionId, StringComparison.OrdinalIgnoreCase));

        LoadSelectedRegionIntoInspector();
        RenderCurrentPage();
    }

    // --- TOOLBAR & MENU HELPERS ---

    private static Button CreateSquareToolButton(string iconData, string tooltip, Action onClick)
    {
        var btn = new Button
        {
            Width = 42,
            Height = 42,
            Padding = new Thickness(0),
            HorizontalContentAlignment = HorizontalAlignment.Center,
            VerticalContentAlignment = LayoutVerticalAlignment.Center,
            CornerRadius = new CornerRadius(11),
            Background = IdleToolBrush,
            BorderBrush = IdleBorderBrush,
            BorderThickness = new Thickness(1),
            Foreground = IdleIconForeground,
            Content = EditorIcons.Create(iconData, 20)
        };
        ToolTip.SetTip(btn, tooltip);
        btn.Click += (_, _) => onClick();
        return btn;
    }

    private static ToggleButton CreateSquareToggleButton(string iconData, string tooltip)
    {
        var btn = new ToggleButton
        {
            Width = 42,
            Height = 42,
            Padding = new Thickness(0),
            HorizontalContentAlignment = HorizontalAlignment.Center,
            VerticalContentAlignment = LayoutVerticalAlignment.Center,
            CornerRadius = new CornerRadius(11),
            Background = IdleToolBrush,
            BorderBrush = IdleBorderBrush,
            BorderThickness = new Thickness(1),
            Foreground = IdleIconForeground,
            Content = EditorIcons.Create(iconData, 20)
        };
        ToolTip.SetTip(btn, tooltip);
        return btn;
    }

    private void SetActiveTool(EditorTool tool)
    {
        _currentTool = tool;
        ClearPenPath();
        UpdateToolButtonHighlights();
        UpdateCanvasCursor(overlayPos: null, controlPos: null);
        _statusText.Text = tool switch
        {
            EditorTool.MagicWand => "Magic Wand: click an existing contour to select it, or click a new bubble to trace contour + OCR + translate.",
            _ => "Pen Tool: click = polygon corner | click + drag = Bézier curve | click first point or Enter to close | Esc to cancel."
        };
    }

    private void UpdateToolButtonHighlights()
    {
        StyleToolButton(_magicWandBtn, _currentTool == EditorTool.MagicWand);
        StyleToolButton(_penToolBtn, _currentTool == EditorTool.PenTool);

        var textHidden = _toggleTextBtn.IsChecked == true;
        _toggleTextBtn.Content = EditorIcons.Create(textHidden ? EditorIcons.TextHidden : EditorIcons.TextVisible, 20);
        StyleToolButton(_toggleTextBtn, textHidden);

        var bordersHidden = _toggleBordersBtn.IsChecked == true;
        _toggleBordersBtn.Content = EditorIcons.Create(bordersHidden ? EditorIcons.BordersHidden : EditorIcons.BordersVisible, 20);
        StyleToolButton(_toggleBordersBtn, bordersHidden);
    }

    private static void StyleToolButton(Button btn, bool active)
    {
        btn.Background = active ? ActiveToolBrush : IdleToolBrush;
        btn.BorderBrush = active ? ActiveBorderBrush : IdleBorderBrush;
        btn.Foreground = active ? ActiveIconForeground : IdleIconForeground;
    }

    private void RebuildLanguageMenu()
    {
        _languageMenu.Items.Clear();

        var manageLangsItem = new MenuItem { Header = "Languages & Fonts Manager..." };
        manageLangsItem.Click += async (_, _) => await OpenLanguagesAndFontsManagerAsync();
        _languageMenu.Items.Add(manageLangsItem);

        var origCode = _package.Manifest.Metadata.DefaultLanguage;
        var origHeader = new MenuItem
        {
            Header = $"Source (Original): {origCode.ToUpperInvariant()}",
            IsEnabled = false
        };
        _languageMenu.Items.Add(origHeader);
        _languageMenu.Items.Add(new Separator());

        foreach (var lang in _package.Manifest.Languages)
        {
            var isCurrent = string.Equals(lang.Code, _currentLanguage, StringComparison.OrdinalIgnoreCase);
            var isOrig = string.Equals(lang.Code, origCode, StringComparison.OrdinalIgnoreCase);
            var suffix = isOrig ? " [Original]" : string.Empty;
            var item = new MenuItem { Header = isCurrent ? $"✓ {lang.Name} ({lang.Code}){suffix}" : $"   {lang.Name} ({lang.Code}){suffix}" };
            var code = lang.Code;
            item.Click += (_, _) => SwitchLanguage(code);
            _languageMenu.Items.Add(item);
        }

        _languageMenu.Items.Add(new Separator());

        var addCustomItem = new MenuItem { Header = "+ Add Language..." };
        addCustomItem.Click += async (_, _) =>
        {
            var added = await EditorDialogs.ShowAddLanguageDialogAsync(this);
            if (added.HasValue)
                AddLanguage(added.Value.Code, added.Value.Name);
        };
        _languageMenu.Items.Add(addCustomItem);

        var quickMenu = new MenuItem { Header = "Quick Add Language" };
        foreach (var (code, name) in new[] { ("it", "Italiano"), ("en", "English"), ("es", "Español"), ("fr", "Français"), ("de", "Deutsch"), ("ja", "日本語") })
        {
            var qItem = new MenuItem { Header = $"{name} ({code})" };
            qItem.Click += (_, _) => AddLanguage(code, name);
            quickMenu.Items.Add(qItem);
        }
        _languageMenu.Items.Add(quickMenu);

        _languageMenu.Items.Add(new Separator());

        var autoTransItem = new MenuItem { Header = _autoTranslateNewBubbles ? "✓ Auto-Translate New Bubbles" : "   Auto-Translate New Bubbles" };
        autoTransItem.Click += (_, _) =>
        {
            _autoTranslateNewBubbles = !_autoTranslateNewBubbles;
            RebuildLanguageMenu();
            _statusText.Text = _autoTranslateNewBubbles
                ? "Auto-translate ON: every Magic Wand / Pen click will also translate into other comic languages."
                : "Auto-translate OFF: translate manually when ready.";
        };
        _languageMenu.Items.Add(autoTransItem);

        var translatePageItem = new MenuItem { Header = $"Translate Current Page → '{_currentLanguage}'" };
        translatePageItem.Click += async (_, _) => await TranslateCurrentPageAsync();
        _languageMenu.Items.Add(translatePageItem);

        var translateComicItem = new MenuItem { Header = $"Translate Entire Comic → '{_currentLanguage}'" };
        translateComicItem.Click += async (_, _) => await TranslateEntireComicAsync();
        _languageMenu.Items.Add(translateComicItem);

        var translationSettingsItem = new MenuItem { Header = "Translation Settings..." };
        translationSettingsItem.Click += async (_, _) =>
        {
            if (await EditorDialogs.ShowTranslationSettingsDialogAsync(this, _translationSettings))
                _statusText.Text = $"Translation provider set to {_translationSettings.Provider} (source: '{_translationSettings.SourceLanguage}').";
        };
        _languageMenu.Items.Add(translationSettingsItem);

        _languageMenu.Items.Add(new Separator());

        var importFontItem = new MenuItem { Header = "Import Custom Font (.ttf / .otf)..." };
        importFontItem.Click += async (_, _) => await ImportCustomFontAsync();
        _languageMenu.Items.Add(importFontItem);

        var activeEntry = _package.Manifest.Languages.FirstOrDefault(
            l => string.Equals(l.Code, _currentLanguage, StringComparison.OrdinalIgnoreCase));
        _activeLangBadge.Text = activeEntry is not null
            ? $"Lang: {activeEntry.Name} ({activeEntry.Code})"
            : $"Lang: {_currentLanguage}";
    }

    private void SwitchLanguage(string code)
    {
        _currentLanguage = code;
        _regionDisplayLanguages.Clear(); // Global switch updates all bubbles to the chosen language
        RebuildLanguageMenu();
        LoadSelectedRegionIntoInspector();
        RenderCurrentPage();
    }

    private async Task OpenLanguagesAndFontsManagerAsync()
    {
        var dlg = new LanguagesAndFontsDialog(_package, _typeFontPresets, _languageFontPresets);
        await dlg.ShowDialog(this);

        // If the currently active language was deleted, fall back to the comic's original language
        if (!_package.Manifest.Languages.Any(l => string.Equals(l.Code, _currentLanguage, StringComparison.OrdinalIgnoreCase)))
            _currentLanguage = _package.Manifest.Metadata.DefaultLanguage;

        // Clean any per-region display overrides pointing to a deleted language
        var validLangs = new HashSet<string>(_package.Manifest.Languages.Select(l => l.Code), StringComparer.OrdinalIgnoreCase);
        foreach (var key in _regionDisplayLanguages.Keys.ToList())
        {
            if (!validLangs.Contains(_regionDisplayLanguages[key]))
                _regionDisplayLanguages.Remove(key);
        }

        SyncAllTypePresetStyles();
        RebuildLanguageMenu();
        LoadSelectedRegionIntoInspector();
        RenderCurrentPage();
        _statusText.Text = "Updated languages and per-language font presets.";
    }

    private async Task StartNewProjectInteractiveAsync()
    {
        var chosen = await EditorDialogs.ShowSelectComicLanguageDialogAsync(this, "Lingua originale del nuovo fumetto");
        if (!chosen.HasValue)
            return;

        StartNewProject(chosen.Value.Code, chosen.Value.Name);
    }

    private void StartNewProject(string langCode = "it", string langName = "Italiano")
    {
        ClearPenPath();
        LoadPackage(CreateBlankPackage(langCode, langName));
        _statusText.Text = $"Started a new project (original language: {langName} [{langCode}]).";
    }

    // --- PACKAGE LOADING & PRESET STYLES ---

    private void LoadPackage(
        ComicPackage package,
        Dictionary<string, byte[]>? originals = null)
    {
        _package = package;
        _originalPages = originals is not null
            ? new Dictionary<string, byte[]>(originals, StringComparer.OrdinalIgnoreCase)
            : package.Pages.ToDictionary(kv => kv.Key, kv => kv.Value.ToArray(), StringComparer.OrdinalIgnoreCase);

        _regionDisplayLanguages.Clear();

        _currentPageIndex = 0;
        _selectedRegion = null;
        _currentLanguage = package.Manifest.Metadata.DefaultLanguage;

        SyncAllTypePresetStyles();

        _suppressUiEvents = true;
        try
        {
            Title = string.IsNullOrWhiteSpace(_package.Manifest.Metadata.Title)
                ? "ComicISO Editor"
                : $"ComicISO Editor — {_package.Manifest.Metadata.Title}";
            RebuildPageCards();
            if (_package.Manifest.Pages.Count > 0)
                _pagesList.SelectedIndex = 0;

            RebuildLanguageMenu();
            RefreshRegionLangCombo();
        }
        finally
        {
            _suppressUiEvents = false;
        }

        LoadSelectedRegionIntoInspector();
        RenderCurrentPage();
    }

    private void RebuildPageCards()
    {
        foreach (var card in _pageCards)
            card.Dispose();
        _pageCards.Clear();

        for (var i = 0; i < _package.Manifest.Pages.Count; i++)
        {
            var page = _package.Manifest.Pages[i];
            Bitmap? thumb = null;
            if (_package.Pages.TryGetValue(page.File, out var bytes))
                thumb = CreateCardThumbnail(bytes);

            _pageCards.Add(new PageCardItem
            {
                PageNumber = i + 1,
                PageId = page.Id,
                Thumbnail = thumb
            });
        }
    }

    private void ReorderPage(string pageId, int insertionIndex)
    {
        var oldIndex = _package.Manifest.Pages.FindIndex(page => page.Id == pageId);
        var newIndex = EditorPageOrder.MovePage(_package, pageId, insertionIndex);
        if (oldIndex == newIndex)
            return;

        _suppressUiEvents = true;
        try
        {
            _pageCards.Move(oldIndex, newIndex);
            for (var index = 0; index < _pageCards.Count; index++)
                _pageCards[index].PageNumber = index + 1;

            _currentPageIndex = newIndex;
            _pagesList.SelectedIndex = newIndex;
            _selectedRegion = null;
            ClearPenPath();
        }
        finally
        {
            _suppressUiEvents = false;
        }

        _pagesList.ScrollIntoView(newIndex);
        LoadSelectedRegionIntoInspector();
        RenderCurrentPage();
        _statusText.Text = $"Moved page {oldIndex + 1} to position {newIndex + 1}. Save the .ciso to keep the new order.";
    }

    private static Bitmap? CreateCardThumbnail(byte[] imageBytes, int maxHeight = 132)
    {
        using var data = SKData.CreateCopy(imageBytes);
        using var src = SKImage.FromEncodedData(data);
        if (src is null)
            return null;

        var scale = Math.Min(1.0, (double)maxHeight / Math.Max(1, src.Height));
        var w = Math.Max(1, (int)Math.Round(src.Width * scale));
        var h = Math.Max(1, (int)Math.Round(src.Height * scale));

        using var surface = SKSurface.Create(new SKImageInfo(w, h, SKColorType.Rgba8888, SKAlphaType.Opaque));
        surface.Canvas.Clear(SKColors.White);
        surface.Canvas.DrawImage(src, new SKRect(0, 0, w, h), new SKSamplingOptions(SKFilterMode.Linear, SKMipmapMode.None));
        using var snap = surface.Snapshot();
        using var png = snap.Encode(SKEncodedImageFormat.Png, 85);
        using var ms = new MemoryStream(png.ToArray());
        return new Bitmap(ms);
    }

    private void SyncAllTypePresetStyles()
    {
        foreach (var rt in Enum.GetValues<RegionType>())
            EnsureStyleForRegionType(rt);
    }

    private string EnsureStyleForRegionType(RegionType type)
    {
        var styleId = type.ToString().ToLowerInvariant();
        var presetFontId = _typeFontPresets.TryGetValue(type, out var id) ? id : "comic-neue";

        // Embed built-in font automatically if it belongs to the built-in catalog
        if (ComicFontCatalog.BuiltInFonts.Any(b => string.Equals(b.Id, presetFontId, StringComparison.OrdinalIgnoreCase)))
            ComicFontCatalog.EnsureBuiltInFontEmbedded(_package, presetFontId);

        var avgHeight = _package.Manifest.Pages.Count > 0
            ? _package.Manifest.Pages.Average(p => (double)p.Height)
            : 1400.0;
        var scale = Math.Clamp(avgHeight / 1400.0, 0.75, 4.0);

        var existing = _package.Layout.Styles.FirstOrDefault(s => string.Equals(s.Id, styleId, StringComparison.OrdinalIgnoreCase));
        if (existing is not null)
        {
            existing.FontId = presetFontId;
            return existing.Id;
        }

        var style = type switch
        {
            RegionType.Sfx => new TextStyle
            {
                Id = styleId,
                FontId = presetFontId,
                FontSize = Math.Round(72 * scale),
                Color = "#FF2200",
                StrokeColor = "#FFFFFF",
                StrokeWidth = Math.Round(6 * scale, 1),
                Bold = true,
                Uppercase = true
            },
            RegionType.Shout => new TextStyle
            {
                Id = styleId,
                FontId = presetFontId,
                FontSize = Math.Round(40 * scale),
                Color = "#111111",
                Bold = true,
                Uppercase = true
            },
            RegionType.Caption => new TextStyle
            {
                Id = styleId,
                FontId = presetFontId,
                FontSize = Math.Round(28 * scale),
                Color = "#111111",
                Italic = true
            },
            RegionType.Thought => new TextStyle
            {
                Id = styleId,
                FontId = presetFontId,
                FontSize = Math.Round(30 * scale),
                Color = "#1A1A22",
                Italic = true
            },
            _ => new TextStyle
            {
                Id = styleId,
                FontId = presetFontId,
                FontSize = Math.Round(32 * scale),
                Color = "#111111",
                Uppercase = true
            }
        };

        _package.Layout.Styles.Add(style);
        return style.Id;
    }

    private void ApplyTypePresetToRegion(TextRegion region, bool clearFontOverride)
    {
        region.StyleId = EnsureStyleForRegionType(region.Type);
        if (clearFontOverride)
        {
            var entry = FindLocaleEntry(region.Id);
            if (entry is not null)
                entry.FontId = null;
        }
    }

    private void AddLanguage(string? rawCode, string? displayName = null)
    {
        var code = (rawCode ?? string.Empty).Trim().ToLowerInvariant();
        if (string.IsNullOrWhiteSpace(code))
            return;

        if (_package.Manifest.Languages.Any(l => string.Equals(l.Code, code, StringComparison.OrdinalIgnoreCase)))
        {
            SwitchLanguage(code);
            return;
        }

        var name = !string.IsNullOrWhiteSpace(displayName)
            ? displayName.Trim()
            : code switch
            {
                "it" => "Italiano",
                "en" => "English",
                "es" => "Español",
                "fr" => "Français",
                "de" => "Deutsch",
                "ja" => "日本語",
                _ => code.ToUpperInvariant()
            };

        _package.Manifest.Languages.Add(new LanguageEntry
        {
            Code = code,
            Name = name,
            File = $"locales/{code}.xml"
        });
        _package.Locales[code] = new ComicLocale { Language = code };

        if (code is "ja" or "zh" or "ko" && !_languageFontPresets.ContainsKey(code))
        {
            _languageFontPresets[code] = new Dictionary<RegionType, string>
            {
                [RegionType.Speech] = "sys:Yu Gothic",
                [RegionType.Thought] = "sys:Meiryo",
                [RegionType.Shout] = "sys:Yu Gothic",
                [RegionType.Caption] = "sys:Meiryo",
                [RegionType.Sfx] = "sys:Yu Gothic"
            };
        }

        SwitchLanguage(code);
        _statusText.Text = $"Added language '{name}' ({code}).";
    }

    // --- CANVAS POINTER FEEDBACK ---
    private void SetPointerPhase(EditorOperationPhase phase, Point? position = null)
    {
        _pointerPhase = phase;
        Cursor = phase == EditorOperationPhase.None ? null : _waitCursor;
        _canvasViewport.Cursor = Cursor;
        if (phase != EditorOperationPhase.None)
        {
            _progressBar.IsVisible = false;
            _progressBar.IsIndeterminate = false;
        }
        if (position.HasValue)
            _regionOverlay.PointerPosition = position.Value;

        UpdateCanvasCursor(position, position);
        _regionOverlay.InvalidateVisual();
    }

    private void UpdateCanvasCursor(Point? overlayPos, Point? controlPos)
    {
        if (_pointerPhase != EditorOperationPhase.None)
        {
            _canvasImage.Cursor = _waitCursor;
            return;
        }

        if (overlayPos.HasValue)
        {
            // Red X delete button or any language tag -> standard arrow
            if (_regionOverlay.HitTestDeleteButton(overlayPos.Value) ||
                _regionOverlay.HitTestLanguageTag(overlayPos.Value, out _, out _))
            {
                _canvasImage.Cursor = _arrowCursor;
                return;
            }
        }

        // Inside any existing contour (when not actively drawing a Pen path) -> standard arrow
        if (controlPos.HasValue && _penAnchors.Count == 0 && TryMapPointerToPage(controlPos.Value, out var pagePt))
        {
            if (IsPointInsideAnyRegion(pagePt))
            {
                _canvasImage.Cursor = _arrowCursor;
                return;
            }
        }

        // Default cursor matches the active tool: Magic Wand icon or Crosshair for manual Pen Tool
        _canvasImage.Cursor = _currentTool == EditorTool.MagicWand
            ? _magicWandCursor
            : _crossCursor;
    }

    private bool IsPointInsideAnyRegion(Point2D pt)
    {
        var pageLayout = GetOrCreateCurrentPageLayout();
        if (pageLayout is null || pageLayout.Regions.Count == 0)
            return false;

        foreach (var region in pageLayout.Regions)
        {
            using var path = ShapeGeometry.CreatePath(region.Shape);
            if (path.Contains((float)pt.X, (float)pt.Y))
                return true;
        }
        return false;
    }

    // --- CANVAS INTERACTION (RED X, MAGIC WAND, PEN TOOL, SELECT) ---

    private async void OnCanvasPointerPressed(object? sender, PointerPressedEventArgs e)
    {
        try
        {
            var props = e.GetCurrentPoint(_canvasImage).Properties;
            var controlPos = e.GetPosition(_canvasImage);
            var overlayPos = e.GetPosition(_regionOverlay);
            _regionOverlay.PointerPosition = overlayPos;

            // Right-click on a language tag opens context menu (Clear text for tag / Clear all / Re-translate)
            if (props.IsRightButtonPressed)
            {
                if (_regionOverlay.HitTestLanguageTag(overlayPos, out var ctxRegion, out var ctxLang) && ctxRegion is not null)
                {
                    ShowLanguageTagContextMenu(ctxRegion, ctxLang, overlayPos);
                    e.Handled = true;
                }
                return;
            }

            if (!props.IsLeftButtonPressed)
                return;

            if (_regionOverlay.HitTestDeleteButton(overlayPos))
            {
                await DeleteSelectedRegionAsync();
                e.Handled = true;
                return;
            }

            if (_regionOverlay.HitTestLanguageTag(overlayPos, out var tagRegion, out var tagLang) && tagRegion is not null)
            {
                await HandleLanguageTagClickAsync(tagRegion, tagLang, overlayPos);
                e.Handled = true;
                return;
            }

            if (!TryMapPointerToPage(controlPos, out var pt))
                return;

            if (_currentTool == EditorTool.MagicWand)
            {
                // Clicking inside an already existing contour simply selects it!
                if (TrySelectExistingRegionAt(pt))
                    return;

                await SmartSelectAtPointAsync(pt, overlayPos);
                return;
            }

            if (_currentTool == EditorTool.PenTool)
            {
                // If not currently drawing a path and clicking inside an existing contour, select it?
                // Keep PenTool pure for drawing (including overlapping shapes), only MagicWand auto-selects existing contours.
                if (_penAnchors.Count >= 3 && (IsNearFirstPenAnchor(controlPos) || e.ClickCount >= 2))
                {
                    await CommitPenPathAsync(overlayPos);
                    return;
                }

                _penAnchors.Add(new PenAnchor(pt));
                _isDraggingPenHandle = true;
                SyncPenOverlay();
                _statusText.Text = $"Pen Tool: {_penAnchors.Count} point(s) — click for corner, drag for Bézier, click first point or Enter to close.";
            }
        }
        catch (Exception ex)
        {
            _statusText.Text = $"Canvas error: {ex.Message}";
        }
    }

    private void ShowLanguageTagContextMenu(TextRegion region, string langCode, Point overlayPos)
    {
        var upper = langCode.ToUpperInvariant();
        var origLang = _package.Manifest.Metadata.DefaultLanguage;
        var isOriginal = string.Equals(langCode, origLang, StringComparison.OrdinalIgnoreCase);

        var clearThisItem = new MenuItem { Header = $"Cancella testo [{upper}] di questo contorno" };
        clearThisItem.Click += (_, _) =>
        {
            if (isOriginal)
                GetOrCreateLocaleEntryForLanguage(region.Id, langCode).Content = string.Empty;
            else if (_package.Locales.TryGetValue(langCode, out var loc))
                loc.Entries.RemoveAll(e => string.Equals(e.RegionId, region.Id, StringComparison.OrdinalIgnoreCase));

            _selectedRegion = region;
            LoadSelectedRegionIntoInspector();
            RenderCurrentPage();
            _statusText.Text = $"Cancellato il testo [{upper}] dal contorno selezionato.";
        };

        var clearAllItem = new MenuItem { Header = $"Cancella TUTTO il testo [{upper}] del fumetto" };
        clearAllItem.Click += (_, _) =>
        {
            if (_package.Locales.TryGetValue(langCode, out var loc))
            {
                if (isOriginal)
                {
                    foreach (var entry in loc.Entries)
                        entry.Content = string.Empty;
                }
                else
                    loc.Entries.Clear();
            }

            LoadSelectedRegionIntoInspector();
            RenderCurrentPage();
            _statusText.Text = $"Cancellati tutti i testi della lingua [{upper}] nel fumetto.";
        };

        var menu = new ContextMenu
        {
            Items = { clearThisItem, clearAllItem }
        };

        if (!string.Equals(langCode, origLang, StringComparison.OrdinalIgnoreCase))
        {
            var retranslateItem = new MenuItem { Header = $"Ri-traduci [{upper}] da [{origLang.ToUpperInvariant()}]" };
            retranslateItem.Click += async (_, _) => await RetranslateRegionFromProjectSourceAsync(region, langCode, overlayPos);
            menu.Items.Add(new Separator());
            menu.Items.Add(retranslateItem);
        }

        menu.Open(_canvasImage);
    }

    private async Task RetranslateRegionFromProjectSourceAsync(TextRegion region, string targetLang, Point overlayPos)
    {
        if (_package.Locales.TryGetValue(targetLang, out var loc))
            loc.Entries.RemoveAll(e => string.Equals(e.RegionId, region.Id, StringComparison.OrdinalIgnoreCase));

        await HandleLanguageTagClickAsync(region, targetLang, overlayPos);
    }

    private async Task HandleLanguageTagClickAsync(TextRegion region, string langCode, Point overlayPos)
    {
        await _operationGate.WaitAsync();
        try
        {
            _selectedRegion = region;
            _regionDisplayLanguages[region.Id] = langCode;

            var hasText = _package.Locales.TryGetValue(langCode, out var targetLoc) &&
                          targetLoc.Entries.Any(e => string.Equals(e.RegionId, region.Id, StringComparison.OrdinalIgnoreCase) && !string.IsNullOrWhiteSpace(e.Content));

            if (!hasText && !string.Equals(langCode, _package.Manifest.Metadata.DefaultLanguage, StringComparison.OrdinalIgnoreCase))
            {
                // Always prioritize the comic's declared original source language!
                var sourceLang = ResolveSourceLanguageForRegion(region.Id, langCode);
                var sourceEntry = sourceLang is not null ? FindLocaleEntryForLanguage(region.Id, sourceLang) : null;

                if (sourceLang is not null && sourceEntry is not null && !string.IsNullOrWhiteSpace(sourceEntry.Content))
                {
                    SetPointerPhase(EditorOperationPhase.Translating, overlayPos);
                    SetBusy(true, $"Translating selected bubble ({sourceLang} → {langCode})...", indeterminate: true);
                    try
                    {
                        var provider = ComicTranslator.CreateProvider(_translationSettings);
                        var translated = await provider.TranslateAsync(sourceEntry.Content, sourceLang, langCode);
                        if (!string.IsNullOrWhiteSpace(translated))
                            SetRegionTextForLanguage(region.Id, langCode, translated);
                    }
                    catch (Exception ex)
                    {
                        _statusText.Text = $"Translation error: {ex.Message}";
                    }
                    finally
                    {
                        SetPointerPhase(EditorOperationPhase.None);
                        SetBusy(false);
                    }
                }
            }

            LoadSelectedRegionIntoInspector();
            RenderCurrentPage();
            _regionTextBox.Focus();
            _statusText.Text = string.Equals(langCode, _package.Manifest.Metadata.DefaultLanguage, StringComparison.OrdinalIgnoreCase)
                ? "Edit the original transcription here; the lettering in the artwork stays unchanged."
                : $"Editing translation in [{langCode.ToUpperInvariant()}] (other bubbles keep their own language).";
        }
        finally
        {
            _operationGate.Release();
        }
    }

    private string? ResolveSourceLanguageForRegion(string regionId, string excludeTargetLang)
    {
        var sourceLanguage = _package.Manifest.Metadata.DefaultLanguage;
        return !string.Equals(sourceLanguage, excludeTargetLang, StringComparison.OrdinalIgnoreCase) &&
               !string.IsNullOrWhiteSpace(FindLocaleEntryForLanguage(regionId, sourceLanguage)?.Content)
            ? sourceLanguage
            : null;
    }

    private string GetActiveLanguageForRegion(string regionId) =>
        _regionDisplayLanguages.TryGetValue(regionId, out var lang) ? lang : _currentLanguage;

    private LocaleEntry? FindLocaleEntryForLanguage(string regionId, string langCode) =>
        _package.Locales.TryGetValue(langCode, out var locale)
            ? locale.Entries.FirstOrDefault(e => string.Equals(e.RegionId, regionId, StringComparison.OrdinalIgnoreCase))
            : null;

    private LocaleEntry GetOrCreateLocaleEntryForLanguage(string regionId, string langCode)
    {
        if (!_package.Locales.TryGetValue(langCode, out var locale))
        {
            locale = new ComicLocale { Language = langCode };
            _package.Locales[langCode] = locale;
        }

        var entry = locale.Entries.FirstOrDefault(e => string.Equals(e.RegionId, regionId, StringComparison.OrdinalIgnoreCase));
        if (entry is null)
        {
            entry = new LocaleEntry { RegionId = regionId };
            locale.Entries.Add(entry);
        }
        return entry;
    }

    private void SetRegionTextForLanguage(string regionId, string langCode, string content) =>
        GetOrCreateLocaleEntryForLanguage(regionId, langCode).Content = content;

    private async Task SmartSelectAtPointAsync(Point2D clickPoint, Point overlayPos)
    {
        await _operationGate.WaitAsync();
        try
        {
            if (_currentPageIndex < 0 || _currentPageIndex >= _package.Manifest.Pages.Count)
                return;

            var targetPackage = _package;
            var page = _package.Manifest.Pages[_currentPageIndex];
            if (!_originalPages.TryGetValue(page.File, out var originalBytes))
                return;

            var originalCopy = originalBytes.ToArray();
            var lang = _package.Manifest.Metadata.DefaultLanguage; // Always OCR in the comic's declared original language!

            // Phase 1: Yellow spinning ring while tracing bubble contour
            SetPointerPhase(EditorOperationPhase.TracingContour, overlayPos);
            SetBusy(true, "Magic Wand: tracing contour...", indeterminate: true);

            var detected = await Task.Run(() => _pointSegmenter.SegmentAtPoint(originalCopy, clickPoint));
            if (detected is null || !ReferenceEquals(_package, targetPackage))
            {
                if (detected is null)
                    _statusText.Text = "No enclosed bubble found at that point. Try clicking inside a bubble or switch to Pen Tool.";
                return;
            }

            // Phase 2: Blue spinning ring while running OCR
            SetPointerPhase(EditorOperationPhase.RunningOcr);
            SetBusy(true, "Magic Wand: reading text with OCR...", indeterminate: true);

            var recognizedText = await Task.Run(() => _ocrProvider.RecognizeText(originalCopy, detected.Shape, lang));
            if (!ReferenceEquals(_package, targetPackage))
                return;

            var pageLayout = GetOrCreateCurrentPageLayout();
            if (pageLayout is null)
                return;

            var regionId = GenerateUniqueRegionId(pageLayout);
            var region = new TextRegion
            {
                Id = regionId,
                Type = detected.SuggestedType,
                StyleId = EnsureStyleForRegionType(detected.SuggestedType),
                ZIndex = pageLayout.Regions.Count + 1,
                AutoFit = true,
                Shape = detected.Shape,
                Padding = ComputeProportionalPadding(detected.Shape)
            };

            pageLayout.Regions.Add(region);
            OriginalTextLayers.PrepareRegion(_package, page, region, originalCopy);
            SetRegionTextForLanguage(region.Id, lang, recognizedText);
            _regionDisplayLanguages[region.Id] = lang;

            if (!string.IsNullOrWhiteSpace(recognizedText))
            {
                await AutoTranslateRegionToOtherLanguagesAsync(region.Id, lang, recognizedText, targetPackage);
            }

            _selectedRegion = region;
            LoadSelectedRegionIntoInspector();
            RenderCurrentPage();
            _statusText.Text = string.IsNullOrWhiteSpace(recognizedText)
                ? "Contour created. OCR found no text; you can enter the original transcription in the Inspector."
                : "Contour and original transcription saved. The artwork is unchanged; choose another language to show a translation.";
        }
        finally
        {
            SetPointerPhase(EditorOperationPhase.None);
            SetBusy(false);
            _operationGate.Release();
        }
    }

    private void OnCanvasPointerMoved(object? sender, PointerEventArgs e)
    {
        var overlayPos = e.GetPosition(_regionOverlay);
        var controlPos = e.GetPosition(_canvasImage);

        _regionOverlay.PointerPosition = overlayPos;
        if (_pointerPhase != EditorOperationPhase.None)
            _regionOverlay.InvalidateVisual();

        UpdateCanvasCursor(overlayPos, controlPos);

        if (_currentTool != EditorTool.PenTool || _penAnchors.Count == 0)
            return;

        if (!TryMapPointerToPage(controlPos, out var current))
            return;

        if (_isDraggingPenHandle)
        {
            var last = _penAnchors[^1];
            var dx = current.X - last.Position.X;
            var dy = current.Y - last.Position.Y;
            if (dx * dx + dy * dy > 16)
            {
                last.HandleOut = current;
                last.HandleIn = new Point2D(last.Position.X - dx, last.Position.Y - dy);
            }
            _regionOverlay.PenHoverPoint = null;
            _regionOverlay.PenHoverClosesPath = false;
        }
        else
        {
            _regionOverlay.PenHoverPoint = current;
            _regionOverlay.PenHoverClosesPath = _penAnchors.Count >= 3 && IsNearFirstPenAnchor(controlPos);
        }

        SyncPenOverlay();
    }

    private void OnCanvasPointerReleased(object? sender, PointerReleasedEventArgs e)
    {
        if (_isDraggingPenHandle)
            _isDraggingPenHandle = false;
    }

    private bool IsNearFirstPenAnchor(Point controlPos)
    {
        if (_penAnchors.Count == 0 || _currentPageIndex < 0 || _currentPageIndex >= _package.Manifest.Pages.Count)
            return false;

        var bounds = _canvasImage.Bounds;
        if (bounds.Width <= 0 || bounds.Height <= 0)
            return false;

        var page = _package.Manifest.Pages[_currentPageIndex];
        var first = _penAnchors[0].Position;
        var fx = first.X / page.Width * bounds.Width;
        var fy = first.Y / page.Height * bounds.Height;
        var dx = controlPos.X - fx;
        var dy = controlPos.Y - fy;
        return (dx * dx + dy * dy) <= 14.0 * 14.0;
    }

    private async Task CommitPenPathAsync(Point? overlayPos = null)
    {
        await _operationGate.WaitAsync();
        try
        {
            var pageLayout = GetOrCreateCurrentPageLayout();
            if (pageLayout is null || _penAnchors.Count < 3)
            {
                ClearPenPath();
                return;
            }

            var page = _package.Manifest.Pages[_currentPageIndex];
            if (!_originalPages.TryGetValue(page.File, out var originalBytes))
                return;
            var targetPackage = _package;
            var region = new TextRegion
            {
                Id = GenerateUniqueRegionId(pageLayout),
                Type = RegionType.Speech,
                StyleId = EnsureStyleForRegionType(RegionType.Speech),
                ZIndex = pageLayout.Regions.Count + 1,
                AutoFit = true,
                Shape = RegionOverlayControl.SamplePenPathToPolygon(_penAnchors)
            };
            region.Padding = ComputeProportionalPadding(region.Shape);
            ClearPenPath();

            var language = _package.Manifest.Metadata.DefaultLanguage;
            SetPointerPhase(EditorOperationPhase.RunningOcr, overlayPos);
            SetBusy(true, "Reading the original text...", indeterminate: true);
            var recognized = await Task.Run(() => _ocrProvider.RecognizeText(originalBytes, region.Shape, language));
            if (!ReferenceEquals(_package, targetPackage))
                return;

            OriginalTextLayers.PrepareRegion(_package, page, region, originalBytes);
            pageLayout.Regions.Add(region);
            SetRegionTextForLanguage(region.Id, language, recognized);
            _regionDisplayLanguages[region.Id] = language;
            _selectedRegion = region;
            if (!string.IsNullOrWhiteSpace(recognized))
                await AutoTranslateRegionToOtherLanguagesAsync(region.Id, language, recognized, targetPackage);

            LoadSelectedRegionIntoInspector();
            RenderCurrentPage();
            _regionTextBox.Focus();
            _statusText.Text = "Contour created. Original artwork is unchanged; its transcription remains editable.";
        }
        finally
        {
            SetPointerPhase(EditorOperationPhase.None);
            SetBusy(false);
            _operationGate.Release();
        }
    }

    private void ClearPenPath()
    {
        _penAnchors.Clear();
        _isDraggingPenHandle = false;
        _regionOverlay.PenAnchors = [];
        _regionOverlay.PenHoverPoint = null;
        _regionOverlay.PenHoverClosesPath = false;
        _regionOverlay.InvalidateVisual();
    }

    private void SyncPenOverlay()
    {
        _regionOverlay.PenAnchors = _penAnchors;
        _regionOverlay.InvalidateVisual();
    }

    private bool TrySelectExistingRegionAt(Point2D pt)
    {
        var pageLayout = GetOrCreateCurrentPageLayout();
        if (pageLayout is null || pageLayout.Regions.Count == 0)
            return false;

        TextRegion? hit = null;
        foreach (var region in pageLayout.Regions.OrderByDescending(r => r.ZIndex))
        {
            using var path = ShapeGeometry.CreatePath(region.Shape);
            if (path.Contains((float)pt.X, (float)pt.Y))
            {
                hit = region;
                break;
            }
        }

        if (hit is null)
            return false;

        _selectedRegion = hit;
        LoadSelectedRegionIntoInspector();
        RenderCurrentPage();
        _statusText.Text = "Contour selected. Edit its transcription or choose a language tag to display a translation.";
        return true;
    }

    // --- ORIGINAL TRANSCRIPTION AND TRANSLATION BACKGROUND ---

    private async Task TranscribeSelectedBubbleAsync()
    {
        await _operationGate.WaitAsync();
        try
        {
            if (_selectedRegion is null || _currentPageIndex < 0 || _currentPageIndex >= _package.Manifest.Pages.Count)
                return;
            var targetPackage = _package;
            var page = _package.Manifest.Pages[_currentPageIndex];
            if (!_originalPages.TryGetValue(page.File, out var originalBytes))
                return;

            var region = _selectedRegion;
            var language = _package.Manifest.Metadata.DefaultLanguage;
            SetPointerPhase(EditorOperationPhase.RunningOcr);
            SetBusy(true, "Reading the original text...", indeterminate: true);
            var text = await Task.Run(() => _ocrProvider.RecognizeText(originalBytes, region.Shape, language));
            if (!ReferenceEquals(_package, targetPackage))
                return;

            OriginalTextLayers.ResampleBackground(page, region, originalBytes);
            var transcription = GetOrCreateLocaleEntryForLanguage(region.Id, language);
            if (!string.IsNullOrWhiteSpace(text))
                transcription.Content = text;

            LoadSelectedRegionIntoInspector();
            RenderCurrentPage();
            _statusText.Text = string.IsNullOrWhiteSpace(text)
                ? "OCR found no text. You can edit the original transcription manually."
                : "Original transcription updated. The artwork and existing translations are unchanged.";
        }
        finally
        {
            SetPointerPhase(EditorOperationPhase.None);
            SetBusy(false);
            _operationGate.Release();
        }
    }

    private void RefreshSelectedBubbleBackground()
    {
        if (_selectedRegion is null || _currentPageIndex < 0 || _currentPageIndex >= _package.Manifest.Pages.Count)
            return;
        var page = _package.Manifest.Pages[_currentPageIndex];
        if (!_originalPages.TryGetValue(page.File, out var originalBytes))
            return;

        OriginalTextLayers.ResampleBackground(page, _selectedRegion, originalBytes);
        RenderCurrentPage();
        _statusText.Text = "Translation fill resampled from the original artwork.";
    }

    // --- TRANSLATION (SINGLE BUBBLE / PAGE / ENTIRE COMIC, ALWAYS EDITABLE) ---

    private string? ResolveTranslationSourceLanguage(string targetLanguage)
    {
        var sourceLanguage = _package.Manifest.Metadata.DefaultLanguage;
        return !string.Equals(sourceLanguage, targetLanguage, StringComparison.OrdinalIgnoreCase) &&
               _package.Locales.TryGetValue(sourceLanguage, out var locale) &&
               locale.Entries.Any(entry => !string.IsNullOrWhiteSpace(entry.Content))
            ? sourceLanguage
            : null;
    }

    private async Task TranslateSelectedBubbleAsync()
    {
        if (_selectedRegion is null)
            return;

        await RunTranslationAsync([_selectedRegion.Id], "selected bubble", GetActiveLanguageForRegion(_selectedRegion.Id));
    }

    private async Task TranslateCurrentPageAsync()
    {
        var pageLayout = GetOrCreateCurrentPageLayout();
        if (pageLayout is null || pageLayout.Regions.Count == 0)
        {
            _statusText.Text = "No bubbles on this page to translate.";
            return;
        }

        await RunTranslationAsync(pageLayout.Regions.Select(r => r.Id), $"page {_currentPageIndex + 1}");
    }

    private async Task TranslateEntireComicAsync()
    {
        var allRegionIds = _package.Layout.Pages.SelectMany(p => p.Regions).Select(r => r.Id).ToList();
        if (allRegionIds.Count == 0)
        {
            _statusText.Text = "No bubbles found in the comic to translate.";
            return;
        }

        await RunTranslationAsync(allRegionIds, "entire comic");
    }

    private async Task RunTranslationAsync(IEnumerable<string> regionIds, string scopeLabel, string? targetLanguage = null)
    {
        var targetLang = targetLanguage ?? _currentLanguage;
        var sourceLang = ResolveTranslationSourceLanguage(targetLang);
        if (sourceLang is null)
        {
            _statusText.Text = "Choose another language and make sure the original transcription is available before translating.";
            return;
        }

        var idList = regionIds.ToList();

        await _operationGate.WaitAsync();
        SetPointerPhase(EditorOperationPhase.Translating);
        SetBusy(true, $"Translating {scopeLabel} ({sourceLang} → {targetLang})...", indeterminate: true);

        try
        {
            var provider = ComicTranslator.CreateProvider(_translationSettings);
            var count = await ComicTranslator.TranslateRegionsAsync(
                _package,
                idList,
                sourceLang,
                targetLang,
                provider,
                overwriteExisting: true,
                progress: null);

            LoadSelectedRegionIntoInspector();
            RenderCurrentPage();
            _statusText.Text = $"Translated {count} bubble(s) ({sourceLang} → {targetLang}) — you can edit any text in the Inspector!";
        }
        catch (Exception ex)
        {
            _statusText.Text = $"Translation error: {ex.Message}";
        }
        finally
        {
            SetPointerPhase(EditorOperationPhase.None);
            SetBusy(false);
            _operationGate.Release();
        }
    }

    private async Task AutoTranslateRegionToOtherLanguagesAsync(
        string regionId,
        string sourceLang,
        string sourceText,
        ComicPackage targetPackage)
    {
        if (!_autoTranslateNewBubbles || string.IsNullOrWhiteSpace(sourceText))
            return;

        var otherLangs = _package.Manifest.Languages
            .Select(l => l.Code)
            .Where(c => !string.Equals(c, sourceLang, StringComparison.OrdinalIgnoreCase))
            .ToList();

        if (otherLangs.Count == 0)
            return;

        SetPointerPhase(EditorOperationPhase.Translating);
        var provider = ComicTranslator.CreateProvider(_translationSettings);

        foreach (var targetLang in otherLangs)
        {
            if (!ReferenceEquals(_package, targetPackage))
                return;

            SetBusy(true, $"Translating bubble ({sourceLang} → {targetLang})...", indeterminate: true);
            try
            {
                var translated = await provider.TranslateAsync(sourceText, sourceLang, targetLang);
                if (!ReferenceEquals(_package, targetPackage) || string.IsNullOrWhiteSpace(translated))
                    continue;

                if (!_package.Locales.TryGetValue(targetLang, out var locale))
                {
                    locale = new ComicLocale { Language = targetLang };
                    _package.Locales[targetLang] = locale;
                }

                var entry = locale.Entries.FirstOrDefault(e => string.Equals(e.RegionId, regionId, StringComparison.OrdinalIgnoreCase));
                if (entry is null)
                    locale.Entries.Add(new LocaleEntry { RegionId = regionId, Content = translated });
                else
                    entry.Content = translated;
            }
            catch
            {
                // Keep workflow non-blocking even if offline / translation API temporarily unavailable
            }
        }
    }

    private async Task DeleteSelectedRegionAsync()
    {
        await _operationGate.WaitAsync();
        try
        {
            var pageLayout = GetOrCreateCurrentPageLayout();
            if (_selectedRegion is null || pageLayout is null)
                return;

            var id = _selectedRegion.Id;
            pageLayout.Regions.Remove(_selectedRegion);

            foreach (var locale in _package.Locales.Values)
                locale.Entries.RemoveAll(e => string.Equals(e.RegionId, id, StringComparison.OrdinalIgnoreCase));

            _selectedRegion = null;
            LoadSelectedRegionIntoInspector();
            RenderCurrentPage();
            _statusText.Text = "Contour deleted. The original artwork is unchanged.";
        }
        finally
        {
            _operationGate.Release();
        }
    }

    // --- INSPECTOR & REGION LIST SYNC ---

    private void LoadSelectedRegionIntoInspector()
    {
        _suppressUiEvents = true;
        try
        {
            RefreshRegionsList();
            RefreshRegionLangCombo();

            var hasRegion = _selectedRegion is not null;
            var originalView = _selectedRegion is not null &&
                !string.IsNullOrWhiteSpace(_selectedRegion.OriginalLanguage) &&
                string.Equals(GetActiveLanguageForRegion(_selectedRegion.Id), _selectedRegion.OriginalLanguage, StringComparison.OrdinalIgnoreCase);
            var canStyleText = hasRegion && !originalView;
            _regionTextLabel.Text = originalView ? "Original transcription (editable)" : "Localized Text";
            ToolTip.SetTip(_regionTextBox, originalView
                ? "Correct the transcription here without changing the original lettering in the artwork."
                : "This text is rendered over the contour when its language is displayed.");
            _regionLangCombo.IsEnabled = hasRegion;
            _regionTypeCombo.IsEnabled = hasRegion;
            _fontSizeSlider.IsEnabled = canStyleText;
            _fontSizeBox.IsEnabled = canStyleText;
            _rotationSlider.IsEnabled = canStyleText;
            _rotationBox.IsEnabled = canStyleText;
            _autoFitCheck.IsEnabled = canStyleText;
            _regionTextBox.IsEnabled = hasRegion;
            _translateBubbleBtn.IsEnabled = _selectedRegion is not null &&
                !string.Equals(GetActiveLanguageForRegion(_selectedRegion.Id), _package.Manifest.Metadata.DefaultLanguage, StringComparison.OrdinalIgnoreCase);
            _ocrBtn.IsEnabled = hasRegion;
            _refreshBackgroundBtn.IsEnabled = hasRegion;
            _deleteRegionBtn.IsEnabled = hasRegion;

            if (_selectedRegion is null)
            {
                _regionTextBox.Text = string.Empty;
                _fontSizeSlider.Value = 0;
                _fontSizeBox.Text = "0";
                _rotationSlider.Value = 0;
                _rotationBox.Text = "0";
                return;
            }

            _regionTypeCombo.SelectedItem = _selectedRegion.Type;
            _rotationSlider.Value = Math.Clamp(_selectedRegion.Rotation, -180, 180);
            _rotationBox.Text = Math.Round(_selectedRegion.Rotation).ToString(CultureInfo.InvariantCulture);
            _autoFitCheck.IsChecked = _selectedRegion.AutoFit;

            var activeLang = GetActiveLanguageForRegion(_selectedRegion.Id);
            _regionLangCombo.SelectedItem = _package.Manifest.Languages.FirstOrDefault(
                l => string.Equals(l.Code, activeLang, StringComparison.OrdinalIgnoreCase));

            var entry = FindLocaleEntry(_selectedRegion.Id);
            _regionTextBox.Text = entry?.Content ?? string.Empty;
            var fontSizeVal = entry?.FontSize ?? 0;
            _fontSizeSlider.Value = Math.Clamp(fontSizeVal, _fontSizeSlider.Minimum, _fontSizeSlider.Maximum);
            _fontSizeBox.Text = Math.Round(fontSizeVal).ToString(CultureInfo.InvariantCulture);
        }
        finally
        {
            _suppressUiEvents = false;
        }
    }

    private void RefreshRegionLangCombo()
    {
        _regionLangCombo.ItemsSource = _package.Manifest.Languages.ToList();
        _regionLangCombo.ItemTemplate = new FuncDataTemplate<LanguageEntry>((language, _) => new TextBlock { Text = language?.Name });
    }

    private void RefreshRegionsList()
    {
        var prevSuppress = _suppressUiEvents;
        _suppressUiEvents = true;
        try
        {
            var pageLayout = GetOrCreateCurrentPageLayout();
            if (pageLayout is null)
            {
                _regionsList.ItemsSource = null;
                return;
            }

            var items = pageLayout.Regions.Select((r, index) =>
            {
                var txt = FindLocaleEntry(r.Id)?.Content ?? string.Empty;
                var preview = txt.Length > 20 ? txt[..20] + "…" : txt;
                return string.IsNullOrWhiteSpace(preview) ? $"Contorno {index + 1}" : preview;
            }).ToList();

            _regionsList.ItemsSource = items;
            _regionsList.SelectedIndex = _selectedRegion is null
                ? -1
                : pageLayout.Regions.IndexOf(_selectedRegion);
        }
        finally
        {
            _suppressUiEvents = prevSuppress;
        }
    }

    private static RegionPadding ComputeProportionalPadding(RegionShape shape)
    {
        var b = ShapeGeometry.GetBounds(shape);
        var padY = Math.Clamp(Math.Round(b.Height * 0.06), 3, 12);
        var padX = Math.Clamp(Math.Round(b.Width * 0.025), 6, 16);
        return new RegionPadding(padY, padX, padY, padX);
    }

    private string GenerateUniqueRegionId(PageLayout pageLayout)
    {
        var existing = new HashSet<string>(
            _package.Layout.Pages.SelectMany(p => p.Regions).Select(r => r.Id),
            StringComparer.OrdinalIgnoreCase);

        var idx = pageLayout.Regions.Count + 1;
        string candidate;
        do
        {
            candidate = $"{pageLayout.PageId}-r{idx:D2}";
            idx++;
        } while (existing.Contains(candidate));

        return candidate;
    }

    private void BakeLanguageFontPresetsIntoLocales()
    {
        var regionsById = _package.Layout.Pages
            .SelectMany(p => p.Regions)
            .ToDictionary(r => r.Id, StringComparer.OrdinalIgnoreCase);

        foreach (var (langCode, langFonts) in _languageFontPresets)
        {
            if (!_package.Locales.TryGetValue(langCode, out var locale))
                continue;

            foreach (var entry in locale.Entries)
            {
                if (string.IsNullOrWhiteSpace(entry.FontId) &&
                    regionsById.TryGetValue(entry.RegionId, out var region) &&
                    langFonts.TryGetValue(region.Type, out var fontId))
                {
                    entry.FontId = fontId;
                }
            }
        }
    }

    private async Task ImportCustomFontAsync()
    {
        var files = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = "Import Custom Comic Font (.ttf / .otf / .woff2)",
            AllowMultiple = false,
            FileTypeFilter =
            [
                new FilePickerFileType("Font Files") { Patterns = ["*.ttf", "*.otf", "*.woff2"] },
                FilePickerFileTypes.All
            ]
        });

        if (files.Count == 0)
            return;

        try
        {
            await using var stream = await files[0].OpenReadAsync();
            using var ms = new MemoryStream();
            await stream.CopyToAsync(ms);

            var entry = ComicFontCatalog.ImportCustomFont(_package, files[0].Name, ms.ToArray());

            LoadSelectedRegionIntoInspector();
            RenderCurrentPage();
            _statusText.Text = $"Imported & embedded custom font '{entry.Family}'. Assign it in Language → Languages & Fonts Manager.";
        }
        catch (Exception ex)
        {
            _statusText.Text = $"Font import error: {ex.Message}";
        }
    }

    private LocaleEntry? FindLocaleEntry(string regionId) =>
        FindLocaleEntryForLanguage(regionId, GetActiveLanguageForRegion(regionId));

    private LocaleEntry GetOrCreateLocaleEntry(string regionId) =>
        GetOrCreateLocaleEntryForLanguage(regionId, GetActiveLanguageForRegion(regionId));

    private void SetRegionText(string regionId, string content) =>
        SetRegionTextForLanguage(regionId, GetActiveLanguageForRegion(regionId), content);

    private PageLayout? GetOrCreateCurrentPageLayout()
    {
        if (_currentPageIndex < 0 || _currentPageIndex >= _package.Manifest.Pages.Count)
            return null;

        var pageId = _package.Manifest.Pages[_currentPageIndex].Id;
        var layout = _package.Layout.Pages.FirstOrDefault(p => string.Equals(p.PageId, pageId, StringComparison.OrdinalIgnoreCase));
        if (layout is null)
        {
            layout = new PageLayout { PageId = pageId };
            _package.Layout.Pages.Add(layout);
        }
        return layout;
    }

    private bool TryMapPointerToPage(Point pointerPos, out Point2D pagePoint)
    {
        pagePoint = default;
        if (_currentPageIndex < 0 || _currentPageIndex >= _package.Manifest.Pages.Count)
            return false;

        var bounds = _canvasImage.Bounds;
        if (bounds.Width <= 0 || bounds.Height <= 0)
            return false;

        var page = _package.Manifest.Pages[_currentPageIndex];
        pagePoint = new Point2D(
            Math.Clamp(pointerPos.X / bounds.Width * page.Width, 0, page.Width),
            Math.Clamp(pointerPos.Y / bounds.Height * page.Height, 0, page.Height));
        return true;
    }

    private LocaleEntry? ResolveEffectiveLocaleEntry(TextRegion region)
    {
        var activeLang = GetActiveLanguageForRegion(region.Id);
        var entry = FindLocaleEntryForLanguage(region.Id, activeLang);
        if (entry is null)
            return null;

        // If this language has a dedicated font set (e.g. Japanese CJK fonts), apply it cleanly!
        if (string.IsNullOrWhiteSpace(entry.FontId) &&
            _languageFontPresets.TryGetValue(activeLang, out var langFonts) &&
            langFonts.TryGetValue(region.Type, out var langFontId))
        {
            return new LocaleEntry
            {
                RegionId = entry.RegionId,
                Content = entry.Content,
                FontId = langFontId,
                FontSize = entry.FontSize,
                WritingMode = entry.WritingMode,
                Rotation = entry.Rotation,
                OffsetX = entry.OffsetX,
                OffsetY = entry.OffsetY
            };
        }

        return entry;
    }

    private void RenderCurrentPage()
    {
        if (_currentPageIndex < 0 || _currentPageIndex >= _package.Manifest.Pages.Count)
            return;

        var page = _package.Manifest.Pages[_currentPageIndex];
        if (!_package.Pages.TryGetValue(page.File, out var pageBytes))
            return;

        using var data = SKData.CreateCopy(pageBytes);
        using var artwork = SKImage.FromEncodedData(data);
        if (artwork is null)
            return;

        var targetW = Math.Min(1100, Math.Max(600, page.Width));
        var targetH = (int)Math.Round(targetW * ((double)page.Height / page.Width));

        using var bitmap = new SKBitmap(targetW, targetH, SKColorType.Rgba8888, SKAlphaType.Premul);
        using var canvas = new SKCanvas(bitmap);
        using var fontCache = ComicFontCache.FromPackage(_package);

        _package.Locales.TryGetValue(_currentLanguage, out var locale);
        var pageLayout = GetOrCreateCurrentPageLayout();
        var regionsById = pageLayout?.Regions.ToDictionary(r => r.Id, StringComparer.OrdinalIgnoreCase)
                          ?? new Dictionary<string, TextRegion>(StringComparer.OrdinalIgnoreCase);

        var options = new ComicRenderOptions
        {
            ShowRegionOutlines = false,
            HideText = _toggleTextBtn.IsChecked == true,
            ResolveLanguageCode = GetActiveLanguageForRegion,
            ResolveLocaleEntry = regionId => regionsById.TryGetValue(regionId, out var r)
                ? ResolveEffectiveLocaleEntry(r)
                : FindLocaleEntryForLanguage(regionId, GetActiveLanguageForRegion(regionId))
        };

        _renderer.RenderPage(canvas, new SKSize(targetW, targetH), artwork, page, pageLayout, _package.Layout, locale, fontCache, options);

        using var img = SKImage.FromBitmap(bitmap);
        using var png = img.Encode(SKEncodedImageFormat.Png, 100);
        using var ms = new MemoryStream(png.ToArray());

        var prev = _canvasImage.Source as IDisposable;
        _canvasImage.Source = new Bitmap(ms);
        prev?.Dispose();

        FitCanvasToViewport();

        _regionOverlay.PageWidth = page.Width;
        _regionOverlay.PageHeight = page.Height;
        _regionOverlay.Regions = pageLayout?.Regions ?? [];
        _regionOverlay.SelectedRegion = _selectedRegion;
        _regionOverlay.LanguageCodes = _package.Manifest.Languages.Select(l => l.Code).ToList();
        _regionOverlay.ShowOutlines = _toggleBordersBtn.IsChecked != true;
        _regionOverlay.InvalidateVisual();
    }

    private void OnCanvasPointerWheelChanged(object? sender, PointerWheelEventArgs e)
    {
        if (!e.KeyModifiers.HasFlag(KeyModifiers.Control) && !e.KeyModifiers.HasFlag(KeyModifiers.Meta))
            return;

        var step = e.Delta.Y > 0 ? 10.0 : -10.0;
        _zoomSlider.Value = Math.Clamp(_zoomSlider.Value + step, _zoomSlider.Minimum, _zoomSlider.Maximum);
        e.Handled = true;
    }

    private void FitCanvasToViewport()
    {
        if (_package.Manifest.Pages.Count == 0 || _canvasViewport.Bounds.Width < 1 || _canvasViewport.Bounds.Height < 1)
            return;
        var page = _package.Manifest.Pages[_currentPageIndex];
        var ratio = (double)Math.Max(1, page.Width) / Math.Max(1, page.Height);
        _baseCanvasWidth = Math.Min(Math.Max(120, _canvasViewport.Bounds.Width - 56), Math.Max(120, _canvasViewport.Bounds.Height - 56) * ratio);
        _baseCanvasHeight = _baseCanvasWidth / ratio;
        ApplyZoom();
    }

    private void ApplyZoom()
    {
        _canvasHost.Width = _baseCanvasWidth * _zoomFactor;
        _canvasHost.Height = _baseCanvasHeight * _zoomFactor;
        _zoomResetBtn.Content = Math.Abs(_zoomFactor - 1) < .001 ? "Fit" : $"{Math.Round(_zoomFactor * 100)}%";
        _regionOverlay.InvalidateVisual();
    }

    private void SetBusy(bool isBusy, string? message = null, double? percent = null, bool indeterminate = false, bool blockTools = true)
    {
        _ = blockTools;
        if (_pointerPhase != EditorOperationPhase.None)
        {
            _progressBar.IsVisible = false;
            _progressBar.IsIndeterminate = false;
            return;
        }
        _progressBar.IsVisible = isBusy;
        _progressBar.IsIndeterminate = isBusy && indeterminate;
        if (percent.HasValue)
            _progressBar.Value = Math.Clamp(percent.Value, 0, 100);
        if (!string.IsNullOrWhiteSpace(message))
            _statusText.Text = message;
    }

    // --- FILE OPERATIONS ---

    private async Task LoadDemoAsync()
    {
        SetBusy(true, "Opening sample comic...", indeterminate: true);
        try
        {
            var package = await Task.Run(SampleComicBuilder.BuildPackage);
            ClearPenPath();
            LoadPackage(package);
            _statusText.Text = "Demo loaded — select a dialogue page and trace a bubble to transcribe its original text. Language tags preview translations.";
        }
        catch (Exception ex)
        {
            _statusText.Text = $"Demo error: {ex.Message}";
        }
        finally
        {
            SetBusy(false);
        }
    }

    private async Task ImportSourceAsync()
    {
        var files = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = "Import CBZ, CBR, CB7, PDF or Comic Images",
            AllowMultiple = true,
            FileTypeFilter =
            [
                new FilePickerFileType("Comics, PDF & Images")
                {
                    Patterns = ["*.cbz", "*.cbr", "*.cb7", "*.cbt", "*.pdf", "*.zip", "*.png", "*.jpg", "*.jpeg", "*.webp"]
                },
                FilePickerFileTypes.All
            ]
        });

        if (files.Count == 0)
            return;

        var paths = files.Select(f => f.TryGetLocalPath()).Where(p => !string.IsNullOrWhiteSpace(p)).Cast<string>().ToList();
        if (paths.Count == 0)
            return;

        var chosenLang = await EditorDialogs.ShowSelectComicLanguageDialogAsync(this, "Lingua originale del fumetto importato");
        if (!chosenLang.HasValue)
            return;

        await ImportPathsAsync(paths, chosenLang.Value.Code, chosenLang.Value.Name);
    }

    private async Task ImportPathsAsync(List<string> paths, string sourceLangCode = "it", string sourceLangName = "Italiano")
    {
        var title = Directory.Exists(paths[0])
            ? new DirectoryInfo(paths[0]).Name
            : Path.GetFileNameWithoutExtension(paths[0]);

        // Initialize an empty live package with the declared original language!
        var livePkg = new ComicPackage
        {
            Manifest = new ComicManifest
            {
                Metadata = new ComicMetadata
                {
                    Title = string.IsNullOrWhiteSpace(title) ? "Untitled Comic" : title,
                    DefaultLanguage = sourceLangCode,
                    Year = DateTime.UtcNow.Year
                },
                Languages = [new LanguageEntry { Code = sourceLangCode, Name = sourceLangName, File = $"locales/{sourceLangCode}.xml" }]
            },
            Layout = new ComicLayout()
        };
        livePkg.Locales[sourceLangCode] = new ComicLocale
        {
            Language = sourceLangCode,
            Metadata = new LocaleMetadata { Title = livePkg.Manifest.Metadata.Title }
        };

        LoadPackage(livePkg);

        var importOpts = new ImportOptions
        {
            DefaultLanguageCode = sourceLangCode,
            DefaultLanguageName = sourceLangName
        };

        var importedCount = 0;
        SetBusy(true, "Opening source...", indeterminate: true, blockTools: false);

        var progress = new Progress<ImportProgress>(p =>
        {
            Dispatcher.UIThread.Post(() =>
            {
                if (p.TotalPages > 0)
                    SetBusy(true, p.Message, percent: (double)p.CurrentPage / p.TotalPages * 100.0, indeterminate: false, blockTools: false);
                else
                    SetBusy(true, p.Message, indeterminate: true, blockTools: false);

                if (p.Page is not null && ReferenceEquals(_package, livePkg))
                {
                    var pg = p.Page;
                    importedCount++;

                    _package.Manifest.Pages.Add(new PageEntry
                    {
                        Id = pg.PageId,
                        File = pg.ArchivePath,
                        Width = pg.Width,
                        Height = pg.Height
                    });
                    _package.Layout.Pages.Add(new PageLayout { PageId = pg.PageId });
                    _package.Pages[pg.ArchivePath] = pg.WebpBytes;
                    _originalPages[pg.ArchivePath] = pg.WebpBytes.ToArray();

                    Bitmap? thumb = null;
                    if (pg.ThumbnailPng.Length > 0)
                    {
                        using var ms = new MemoryStream(pg.ThumbnailPng);
                        thumb = new Bitmap(ms);
                    }

                    _pageCards.Add(new PageCardItem
                    {
                        PageNumber = pg.PageNumber,
                        PageId = pg.PageId,
                        Thumbnail = thumb
                    });

                    // As soon as Page 1 arrives, display it immediately so user can start working right away!
                    if (importedCount == 1)
                    {
                        _package.Manifest.Metadata.CoverPage = pg.PageId;
                        SyncAllTypePresetStyles();
                        _suppressUiEvents = true;
                        try
                        {
                            _currentPageIndex = 0;
                            _pagesList.SelectedIndex = 0;
                        }
                        finally
                        {
                            _suppressUiEvents = false;
                        }
                        LoadSelectedRegionIntoInspector();
                        RenderCurrentPage();
                    }
                }
            });
        });

        try
        {
            await Task.Run(() => paths.Count == 1
                ? ComicImporter.ImportFromPath(paths[0], importOpts, progress: progress)
                : ComicImporter.ImportFromImageFiles(paths, title, importOpts, progress: progress));

            _statusText.Text = $"Import complete — {_package.Manifest.Pages.Count} page(s) ready (original language: {sourceLangName} [{sourceLangCode}]).";
        }
        catch (Exception ex)
        {
            _statusText.Text = $"Import error: {ex.Message}";
        }
        finally
        {
            SetBusy(false);
        }
    }

    private async Task OpenCisoAsync()
    {
        var files = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = "Open ComicISO Archive",
            AllowMultiple = false,
            FileTypeFilter = [new FilePickerFileType("ComicISO Archive") { Patterns = ["*.ciso"] }]
        });

        if (files.Count == 0)
            return;

        var path = files[0].TryGetLocalPath();
        if (string.IsNullOrWhiteSpace(path))
            return;

        SetBusy(true, $"Opening '{Path.GetFileName(path)}'...", indeterminate: true);
        try
        {
            var pkg = await Task.Run(() =>
            {
                using var reader = ComicArchiveReader.Open(path);
                return reader.ToPackage();
            });
            LoadPackage(pkg);
            _statusText.Text = $"Opened '{Path.GetFileName(path)}' ({pkg.Manifest.Pages.Count} pages).";
        }
        catch (Exception ex)
        {
            _statusText.Text = $"Open error: {ex.Message}";
        }
        finally
        {
            SetBusy(false);
        }
    }

    private async Task SaveCisoAsync()
    {
        var file = await StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
        {
            Title = "Save ComicISO Archive",
            SuggestedFileName = $"{(string.IsNullOrWhiteSpace(_package.Manifest.Metadata.Title) ? "comic" : _package.Manifest.Metadata.Title)}.ciso",
            DefaultExtension = "ciso",
            FileTypeChoices = [new FilePickerFileType("ComicISO Archive") { Patterns = ["*.ciso"] }]
        });

        if (file is null)
            return;

        SetBusy(true, $"Saving '{file.Name}'...", indeterminate: true);
        try
        {
            BakeLanguageFontPresetsIntoLocales();
            await using var stream = await file.OpenWriteAsync();
            await Task.Run(() => ComicArchiveWriter.Save(_package, stream));
            _statusText.Text = $"Saved '{file.Name}' successfully.";
        }
        catch (Exception ex)
        {
            _statusText.Text = $"Save error: {ex.Message}";
        }
        finally
        {
            SetBusy(false);
        }
    }

    private static TextBlock CreateSectionHeader(string text) => new()
    {
        Text = text,
        FontSize = 11,
        FontWeight = FontWeight.SemiBold,
        Foreground = StudioTheme.Muted,
        LetterSpacing = 1.6,
        Margin = new Thickness(16, 14, 16, 10)
    };

    private static ComicPackage CreateBlankPackage(string langCode = "it", string langName = "Italiano")
    {
        using var surface = SKSurface.Create(new SKImageInfo(900, 1260));
        var c = surface.Canvas;
        c.Clear(new SKColor(244, 244, 246));

        using var panelPaint = new SKPaint { Color = new SKColor(218, 232, 248), Style = SKPaintStyle.Fill };
        using var borderPaint = new SKPaint { Color = SKColors.Black, Style = SKPaintStyle.Stroke, StrokeWidth = 5 };
        c.DrawRect(new SKRect(40, 40, 860, 1220), panelPaint);
        c.DrawRect(new SKRect(40, 40, 860, 1220), borderPaint);

        using var white = new SKPaint { Color = SKColors.White, Style = SKPaintStyle.Fill, IsAntialias = true };
        c.DrawOval(new SKRect(160, 180, 740, 440), white);
        c.DrawOval(new SKRect(160, 180, 740, 440), borderPaint);

        using var img = surface.Snapshot();
        var bytes = img.Encode(SKEncodedImageFormat.Webp, 90).ToArray();

        var pkg = new ComicPackage
        {
            Manifest = new ComicManifest
            {
                Metadata = new ComicMetadata { Title = "New Comic", DefaultLanguage = langCode, CoverPage = "p001" },
                Languages = [new LanguageEntry { Code = langCode, Name = langName, File = $"locales/{langCode}.xml" }],
                Pages = [new PageEntry { Id = "p001", File = "pages/001.webp", Width = 900, Height = 1260 }]
            },
            Layout = new ComicLayout
            {
                Pages = [new PageLayout { PageId = "p001" }]
            }
        };
        pkg.Locales[langCode] = new ComicLocale { Language = langCode };
        pkg.Pages["pages/001.webp"] = bytes;
        return pkg;
    }
}
