using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using ComicISO.AI;
using ComicISO.Format;
using ComicISO.Format.Models;
using ComicISO.Import;
using ComicISO.Rendering;
using SkiaSharp;
using ComicRenderOptions = ComicISO.Rendering.RenderOptions;
using LayoutVerticalAlignment = Avalonia.Layout.VerticalAlignment;

namespace ComicISO.Editor;

public enum EditorTool
{
    MagicWand,
    PenTool,
    Select
}

public sealed class EditorWindow : Window
{
    private readonly ComicPageRenderer _renderer = new();
    private readonly IInpaintingProvider _bubbleCleaner = new SmartFillBubbleCleaner();
    private readonly IOcrProvider _ocrProvider = new TesseractOcrProvider();
    private readonly IPointBubbleSegmenter _pointSegmenter = new SmartBubbleSegmenter();
    private readonly ComicAnalysisPipeline _aiPipeline = new();

    private readonly ListBox _pagesList;
    private readonly ListBox _regionsList;
    private readonly ComboBox _languageCombo;
    private readonly ComboBox _toolCombo;
    private readonly ToggleButton _toggleTextBtn;
    private readonly CheckBox _previewCheck;
    private readonly TextBox _newLangBox;
    private readonly TextBlock _statusText;
    private readonly ProgressBar _progressBar;
    private readonly Button _importBtn;
    private readonly Button _openBtn;
    private readonly Button _saveBtn;
    private readonly Button _autoDetectBtn;
    private readonly Image _canvasImage;
    private readonly Grid _canvasHost;
    private readonly RegionOverlayControl _regionOverlay;
    private readonly Slider _zoomSlider;
    private readonly Button _zoomResetBtn;

    private double _baseCanvasWidth = 800;
    private double _baseCanvasHeight = 1100;
    private double _zoomFactor = 1.0;

    private sealed record FontChoice(string? FontId, string Label, bool IsBuiltIn);

    // Inspector controls
    private readonly TextBox _titleBox;
    private readonly TextBox _regionIdBox;
    private readonly Button _renameRegionIdBtn;
    private readonly ComboBox _regionTypeCombo;
    private readonly ComboBox _regionStyleCombo;
    private readonly ComboBox _regionFontCombo;
    private readonly Button _importFontBtn;
    private readonly Slider _fontSizeSlider;
    private readonly TextBox _fontSizeBox;
    private readonly Slider _rotationSlider;
    private readonly TextBox _rotationBox;
    private readonly CheckBox _autoFitCheck;
    private readonly TextBox _regionTextBox;
    private readonly Button _ocrAndCleanBtn;
    private readonly Button _cleanBubbleBtn;
    private readonly Button _deleteRegionBtn;

    private ComicPackage _package = CreateBlankPackage();
    private int _currentPageIndex;
    private string _currentLanguage = "it";
    private TextRegion? _selectedRegion;
    private EditorTool _currentTool = EditorTool.MagicWand;
    private bool _suppressUiEvents;

    // Pen Tool (Polygon + Cubic Bézier) state
    private readonly List<PenAnchor> _penAnchors = [];
    private bool _isDraggingPenHandle;

    public EditorWindow(string? initialPath = null)
    {
        Title = "ComicISO Editor";
        Width = 1360;
        Height = 880;
        Background = new SolidColorBrush(Color.Parse("#16181D"));

        // --- TOP TOOLBAR ---
        _importBtn = new Button { Content = "Import CBZ/CBR/PDF/Image" };
        _importBtn.Click += async (_, _) => await ImportSourceAsync();

        _openBtn = new Button { Content = "Open .ciso" };
        _openBtn.Click += async (_, _) => await OpenCisoAsync();

        _saveBtn = new Button { Content = "Save .ciso" };
        _saveBtn.Click += async (_, _) => await SaveCisoAsync();

        _autoDetectBtn = new Button { Content = "Auto-Detect & Clean" };
        _autoDetectBtn.Click += async (_, _) => await AutoDetectCurrentPageAsync();

        _toolCombo = new ComboBox
        {
            Width = 140,
            ItemsSource = Enum.GetValues<EditorTool>(),
            SelectedItem = _currentTool
        };
        _toolCombo.SelectionChanged += (_, _) =>
        {
            if (_toolCombo.SelectedItem is EditorTool tool)
            {
                _currentTool = tool;
                ClearPenPath();
                _statusText.Text = tool switch
                {
                    EditorTool.MagicWand => "MagicWand: click inside any bubble/caption/cloud to trace contour + OCR.",
                    EditorTool.PenTool => "PenTool: click = polygon corner | click + drag = Bézier curve | click first point or Enter to close | Esc to cancel.",
                    _ => "Select: click a contour to select it, or click its red ✕ to delete."
                };
            }
        };

        _languageCombo = new ComboBox { Width = 130 };
        _languageCombo.SelectionChanged += (_, _) =>
        {
            if (_suppressUiEvents) return;
            if (_languageCombo.SelectedItem is LanguageEntry lang)
            {
                _currentLanguage = lang.Code;
                LoadSelectedRegionIntoInspector();
                RenderCurrentPage();
            }
        };

        _newLangBox = new TextBox { Width = 64, PlaceholderText = "en" };
        var addLangBtn = new Button { Content = "+ Lang" };
        addLangBtn.Click += (_, _) => AddLanguage(_newLangBox.Text);

        _previewCheck = new CheckBox { Content = "Hide Borders", VerticalAlignment = LayoutVerticalAlignment.Center };
        _previewCheck.IsCheckedChanged += (_, _) => RenderCurrentPage();

        _toggleTextBtn = new ToggleButton
        {
            Content = "Hide Text",
            VerticalAlignment = LayoutVerticalAlignment.Center
        };
        _toggleTextBtn.IsCheckedChanged += (_, _) =>
        {
            _toggleTextBtn.Content = _toggleTextBtn.IsChecked == true ? "Show Text" : "Hide Text";
            RenderCurrentPage();
        };

        var toolbar = new Border
        {
            Background = new SolidColorBrush(Color.Parse("#22252D")),
            Padding = new Thickness(12, 8),
            Child = new WrapPanel
            {
                Orientation = Orientation.Horizontal,
                ItemSpacing = 8,
                LineSpacing = 6,
                Children =
                {
                    _importBtn,
                    _openBtn,
                    _saveBtn,
                    _autoDetectBtn,
                    new TextBlock { Text = "Tool:", VerticalAlignment = LayoutVerticalAlignment.Center, Foreground = Brushes.LightGray, Margin = new Thickness(8, 0, 0, 0) },
                    _toolCombo,
                    new TextBlock { Text = "Lang:", VerticalAlignment = LayoutVerticalAlignment.Center, Foreground = Brushes.LightGray, Margin = new Thickness(8, 0, 0, 0) },
                    _languageCombo,
                    _newLangBox,
                    addLangBtn,
                    _toggleTextBtn,
                    _previewCheck
                }
            }
        };

        // --- LEFT SIDEBAR (PAGES + REGIONS ID->TEXT) ---
        _pagesList = new ListBox { Background = new SolidColorBrush(Color.Parse("#1C1F26")) };
        _pagesList.SelectionChanged += (_, _) =>
        {
            if (_suppressUiEvents) return;
            if (_pagesList.SelectedIndex >= 0 && _pagesList.SelectedIndex < _package.Manifest.Pages.Count)
            {
                _currentPageIndex = _pagesList.SelectedIndex;
                _selectedRegion = null;
                ClearPenPath();
                LoadSelectedRegionIntoInspector();
                RenderCurrentPage();
            }
        };

        _regionsList = new ListBox { Background = new SolidColorBrush(Color.Parse("#1C1F26")) };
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

        var leftGrid = new Grid
        {
            RowDefinitions = new RowDefinitions("Auto,*,Auto,*")
        };
        var pagesHeader = CreateSectionHeader("PAGES");
        var regionsHeader = CreateSectionHeader("REGIONS (ID → TEXT)");
        Grid.SetRow(pagesHeader, 0);
        Grid.SetRow(_pagesList, 1);
        Grid.SetRow(regionsHeader, 2);
        Grid.SetRow(_regionsList, 3);
        leftGrid.Children.Add(pagesHeader);
        leftGrid.Children.Add(_pagesList);
        leftGrid.Children.Add(regionsHeader);
        leftGrid.Children.Add(_regionsList);

        var leftPane = new Border
        {
            Width = 215,
            Background = new SolidColorBrush(Color.Parse("#1C1F26")),
            BorderBrush = new SolidColorBrush(Color.Parse("#2D313B")),
            BorderThickness = new Thickness(0, 0, 1, 0),
            Child = leftGrid
        };

        // --- CENTER CANVAS + ANIMATED MARCHING ANTS OVERLAY ---
        _canvasImage = new Image
        {
            Stretch = Stretch.Uniform,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = LayoutVerticalAlignment.Center,
            Cursor = new Cursor(StandardCursorType.Cross)
        };
        _canvasImage.PointerPressed += OnCanvasPointerPressed;
        _canvasImage.PointerMoved += OnCanvasPointerMoved;
        _canvasImage.PointerReleased += OnCanvasPointerReleased;

        _regionOverlay = new RegionOverlayControl
        {
            HorizontalAlignment = HorizontalAlignment.Stretch,
            VerticalAlignment = LayoutVerticalAlignment.Stretch
        };

        _canvasHost = new Grid
        {
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = LayoutVerticalAlignment.Center,
            Children = { _canvasImage, _regionOverlay }
        };

        var centerPane = new ScrollViewer
        {
            HorizontalScrollBarVisibility = ScrollBarVisibility.Auto,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            Content = new Border
            {
                Padding = new Thickness(20),
                Child = _canvasHost
            }
        };
        centerPane.AddHandler(PointerWheelChangedEvent, OnCanvasPointerWheelChanged, RoutingStrategies.Tunnel);

        // --- RIGHT INSPECTOR ---
        _titleBox = new TextBox { PlaceholderText = "Comic title" };
        _titleBox.TextChanged += (_, _) =>
        {
            if (!_suppressUiEvents)
                _package.Manifest.Metadata.Title = _titleBox.Text ?? string.Empty;
        };

        _regionIdBox = new TextBox { PlaceholderText = "No region selected" };
        _renameRegionIdBtn = new Button { Content = "Rename ID" };
        _renameRegionIdBtn.Click += (_, _) => RenameSelectedRegionId();

        _regionTypeCombo = new ComboBox { ItemsSource = Enum.GetValues<RegionType>(), HorizontalAlignment = HorizontalAlignment.Stretch };
        _regionTypeCombo.SelectionChanged += (_, _) =>
        {
            if (_suppressUiEvents || _selectedRegion is null) return;
            if (_regionTypeCombo.SelectedItem is RegionType rt)
            {
                _selectedRegion.Type = rt;
                RenderCurrentPage();
            }
        };

        _regionStyleCombo = new ComboBox { HorizontalAlignment = HorizontalAlignment.Stretch };
        _regionStyleCombo.SelectionChanged += (_, _) =>
        {
            if (_suppressUiEvents || _selectedRegion is null) return;
            if (_regionStyleCombo.SelectedItem is string styleId)
            {
                _selectedRegion.StyleId = styleId;
                RenderCurrentPage();
            }
        };

        _regionFontCombo = new ComboBox { HorizontalAlignment = HorizontalAlignment.Stretch };
        _regionFontCombo.SelectionChanged += (_, _) =>
        {
            if (_suppressUiEvents || _selectedRegion is null) return;
            if (_regionFontCombo.SelectedItem is FontChoice choice)
            {
                string? resolvedFontId = choice.FontId;
                if (choice.IsBuiltIn && !string.IsNullOrWhiteSpace(choice.FontId))
                {
                    var embedded = ComicFontCatalog.EnsureBuiltInFontEmbedded(_package, choice.FontId);
                    resolvedFontId = embedded.Id;
                    _statusText.Text = $"Embedded built-in comic font '{embedded.Family}' into .ciso package.";
                }

                var entry = GetOrCreateLocaleEntry(_selectedRegion.Id);
                entry.FontId = resolvedFontId;
                RenderCurrentPage();
            }
        };

        _importFontBtn = new Button
        {
            Content = "+ Import Font (.ttf / .otf)",
            HorizontalAlignment = HorizontalAlignment.Stretch
        };
        _importFontBtn.Click += async (_, _) => await ImportCustomFontAsync();

        _fontSizeSlider = new Slider
        {
            Minimum = 0,
            Maximum = 200,
            Value = 0,
            VerticalAlignment = LayoutVerticalAlignment.Center
        };
        _fontSizeBox = new TextBox
        {
            Width = 58,
            Text = "0",
            VerticalAlignment = LayoutVerticalAlignment.Center
        };
        _fontSizeSlider.PropertyChanged += (_, e) =>
        {
            if (e.Property != RangeBase.ValueProperty || _suppressUiEvents || _selectedRegion is null)
                return;

            var rounded = Math.Round(_fontSizeSlider.Value);
            _suppressUiEvents = true;
            try { _fontSizeBox.Text = rounded.ToString(System.Globalization.CultureInfo.InvariantCulture); }
            finally { _suppressUiEvents = false; }

            var entry = GetOrCreateLocaleEntry(_selectedRegion.Id);
            entry.FontSize = rounded > 0 ? rounded : null;
            RenderCurrentPage();
        };
        _fontSizeBox.TextChanged += (_, _) =>
        {
            if (_suppressUiEvents || _selectedRegion is null)
                return;

            if (!double.TryParse(_fontSizeBox.Text, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var val))
                return;

            val = Math.Max(0, val);
            _suppressUiEvents = true;
            try { _fontSizeSlider.Value = Math.Clamp(val, _fontSizeSlider.Minimum, _fontSizeSlider.Maximum); }
            finally { _suppressUiEvents = false; }

            var entry = GetOrCreateLocaleEntry(_selectedRegion.Id);
            entry.FontSize = val > 0 ? val : null;
            RenderCurrentPage();
        };

        var fontSizeRow = new DockPanel { LastChildFill = true };
        DockPanel.SetDock(_fontSizeBox, Dock.Right);
        _fontSizeBox.Margin = new Thickness(8, 0, 0, 0);
        fontSizeRow.Children.Add(_fontSizeBox);
        fontSizeRow.Children.Add(_fontSizeSlider);

        _rotationSlider = new Slider
        {
            Minimum = -180,
            Maximum = 180,
            Value = 0,
            VerticalAlignment = LayoutVerticalAlignment.Center
        };
        _rotationBox = new TextBox
        {
            Width = 58,
            Text = "0",
            VerticalAlignment = LayoutVerticalAlignment.Center
        };
        _rotationSlider.PropertyChanged += (_, e) =>
        {
            if (e.Property != RangeBase.ValueProperty || _suppressUiEvents || _selectedRegion is null)
                return;

            var rounded = Math.Round(_rotationSlider.Value);
            _suppressUiEvents = true;
            try { _rotationBox.Text = rounded.ToString(System.Globalization.CultureInfo.InvariantCulture); }
            finally { _suppressUiEvents = false; }

            _selectedRegion.Rotation = rounded;
            RenderCurrentPage();
        };
        _rotationBox.TextChanged += (_, _) =>
        {
            if (_suppressUiEvents || _selectedRegion is null)
                return;

            if (!double.TryParse(_rotationBox.Text, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var val))
                return;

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

        _ocrAndCleanBtn = new Button
        {
            Content = "OCR + Clean Bubble",
            HorizontalAlignment = HorizontalAlignment.Stretch
        };
        _ocrAndCleanBtn.Click += async (_, _) => await OcrAndCleanSelectedBubbleAsync();

        _cleanBubbleBtn = new Button
        {
            Content = "Clean Bubble Only",
            HorizontalAlignment = HorizontalAlignment.Stretch
        };
        _cleanBubbleBtn.Click += (_, _) => CleanSelectedBubble();

        _deleteRegionBtn = new Button
        {
            Content = "Delete Region",
            HorizontalAlignment = HorizontalAlignment.Stretch
        };
        _deleteRegionBtn.Click += (_, _) => DeleteSelectedRegion();

        var regionIdRow = new DockPanel { LastChildFill = true };
        DockPanel.SetDock(_renameRegionIdBtn, Dock.Right);
        _renameRegionIdBtn.Margin = new Thickness(6, 0, 0, 0);
        regionIdRow.Children.Add(_renameRegionIdBtn);
        regionIdRow.Children.Add(_regionIdBox);

        var inspectorStack = new StackPanel
        {
            Spacing = 10,
            Margin = new Thickness(12),
            Children =
            {
                new TextBlock { Text = "COMIC TITLE", FontSize = 11, Foreground = Brushes.Gray },
                _titleBox,
                new Separator(),
                new TextBlock { Text = "CONTOUR / TEXT ID", FontSize = 11, Foreground = Brushes.Gray },
                regionIdRow,
                new TextBlock { Text = "Type", FontSize = 12, Foreground = Brushes.LightGray },
                _regionTypeCombo,
                new TextBlock { Text = "Style", FontSize = 12, Foreground = Brushes.LightGray },
                _regionStyleCombo,
                new TextBlock { Text = "Font (embedded in .ciso)", FontSize = 12, Foreground = Brushes.LightGray },
                _regionFontCombo,
                _importFontBtn,
                new TextBlock { Text = "Font Size (0 = style default)", FontSize = 12, Foreground = Brushes.LightGray },
                fontSizeRow,
                new TextBlock { Text = "Rotation (°)", FontSize = 12, Foreground = Brushes.LightGray },
                rotationRow,
                _autoFitCheck,
                new TextBlock { Text = "Localized Text", FontSize = 12, Foreground = Brushes.LightGray },
                _regionTextBox,
                _ocrAndCleanBtn,
                _cleanBubbleBtn,
                _deleteRegionBtn
            }
        };

        var rightPane = new Border
        {
            Width = 310,
            Background = new SolidColorBrush(Color.Parse("#1C1F26")),
            BorderBrush = new SolidColorBrush(Color.Parse("#2D313B")),
            BorderThickness = new Thickness(1, 0, 0, 0),
            Child = new ScrollViewer { Content = inspectorStack }
        };

        // --- STATUS BAR (BOTTOM-LEFT ZOOM SLIDER WITH 100% IN CENTER + STATUS + PROGRESS) ---
        _zoomSlider = new Slider
        {
            Minimum = -100,
            Maximum = 100,
            Value = 0, // 0 = exact center = 100%
            Width = 150,
            VerticalAlignment = LayoutVerticalAlignment.Center
        };
        _zoomSlider.PropertyChanged += (_, e) =>
        {
            if (e.Property == RangeBase.ValueProperty)
            {
                _zoomFactor = Math.Pow(4.0, _zoomSlider.Value / 100.0);
                ApplyZoom();
            }
        };

        _zoomResetBtn = new Button
        {
            Content = "100%",
            Padding = new Thickness(6, 2),
            FontSize = 11,
            MinWidth = 48,
            VerticalAlignment = LayoutVerticalAlignment.Center
        };
        _zoomResetBtn.Click += (_, _) => _zoomSlider.Value = 0;

        var zoomPanel = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 6,
            Margin = new Thickness(0, 0, 16, 0),
            VerticalAlignment = LayoutVerticalAlignment.Center,
            Children =
            {
                new TextBlock { Text = "Zoom:", FontSize = 12, Foreground = Brushes.LightGray, VerticalAlignment = LayoutVerticalAlignment.Center },
                _zoomSlider,
                _zoomResetBtn
            }
        };

        _statusText = new TextBlock
        {
            Text = "Ready — Import a CBZ/CBR/PDF/Image or click inside a bubble (Ctrl+Wheel to zoom).",
            Foreground = Brushes.LightGray,
            FontSize = 12,
            VerticalAlignment = LayoutVerticalAlignment.Center
        };
        _progressBar = new ProgressBar
        {
            Minimum = 0,
            Maximum = 100,
            Value = 0,
            Width = 240,
            Height = 14,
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
            Background = new SolidColorBrush(Color.Parse("#22252D")),
            Padding = new Thickness(12, 6),
            Child = statusDock
        };

        var root = new DockPanel();
        DockPanel.SetDock(toolbar, Dock.Top);
        DockPanel.SetDock(statusBar, Dock.Bottom);
        DockPanel.SetDock(leftPane, Dock.Left);
        DockPanel.SetDock(rightPane, Dock.Right);

        root.Children.Add(toolbar);
        root.Children.Add(statusBar);
        root.Children.Add(leftPane);
        root.Children.Add(rightPane);
        root.Children.Add(centerPane);

        Content = root;

        KeyDown += (_, e) =>
        {
            if (_penAnchors.Count == 0)
                return;

            if (e.Key == Key.Enter && _penAnchors.Count >= 3)
            {
                CommitPenPath();
                e.Handled = true;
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

        if (!string.IsNullOrWhiteSpace(initialPath) && File.Exists(initialPath))
        {
            if (initialPath.EndsWith(ComicConstants.FileExtension, StringComparison.OrdinalIgnoreCase))
            {
                using var r = ComicArchiveReader.Open(initialPath);
                LoadPackage(r.ToPackage());
            }
            else
            {
                LoadPackage(ComicImporter.ImportFromPath(initialPath));
            }
        }
        else
        {
            LoadPackage(_package);
        }
    }

    private void LoadPackage(ComicPackage package)
    {
        _package = package;
        _currentPageIndex = 0;
        _selectedRegion = null;

        _suppressUiEvents = true;
        try
        {
            _titleBox.Text = _package.Manifest.Metadata.Title;
            _pagesList.ItemsSource = _package.Manifest.Pages.Select((p, idx) => $"{idx + 1:D3} ({p.Id})").ToList();
            if (_package.Manifest.Pages.Count > 0)
                _pagesList.SelectedIndex = 0;

            RefreshLanguageCombo();
            _regionStyleCombo.ItemsSource = _package.Layout.Styles.Select(s => s.Id).ToList();
            RefreshFontCombo();
        }
        finally
        {
            _suppressUiEvents = false;
        }

        LoadSelectedRegionIntoInspector();
        RenderCurrentPage();
    }

    private void RefreshLanguageCombo()
    {
        _languageCombo.ItemsSource = null;
        _languageCombo.ItemsSource = _package.Manifest.Languages.ToList();
        _languageCombo.DisplayMemberBinding = new Avalonia.Data.Binding(nameof(LanguageEntry.Name));

        var current = _package.Manifest.Languages.FirstOrDefault(
                          l => string.Equals(l.Code, _currentLanguage, StringComparison.OrdinalIgnoreCase))
                      ?? _package.Manifest.Languages.FirstOrDefault();

        _languageCombo.SelectedItem = current;
        _currentLanguage = current?.Code ?? "it";
    }

    private void AddLanguage(string? rawCode)
    {
        var code = (rawCode ?? string.Empty).Trim().ToLowerInvariant();
        if (string.IsNullOrWhiteSpace(code))
            return;

        if (_package.Manifest.Languages.Any(l => string.Equals(l.Code, code, StringComparison.OrdinalIgnoreCase)))
        {
            _statusText.Text = $"Language '{code}' already exists.";
            return;
        }

        var name = code switch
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

        _currentLanguage = code;
        _newLangBox.Text = string.Empty;

        _suppressUiEvents = true;
        try { RefreshLanguageCombo(); }
        finally { _suppressUiEvents = false; }

        LoadSelectedRegionIntoInspector();
        RenderCurrentPage();
        _statusText.Text = $"Added language '{name}' ({code}).";
    }

    private async void OnCanvasPointerPressed(object? sender, PointerPressedEventArgs e)
    {
        var controlPos = e.GetPosition(_canvasImage);

        // Red "✕" delete button at top-right of selected contour works in ANY tool mode
        if (_regionOverlay.HitTestDeleteButton(e.GetPosition(_regionOverlay)))
        {
            DeleteSelectedRegion();
            e.Handled = true;
            return;
        }

        if (!TryMapPointerToPage(controlPos, out var pt))
            return;

        if (_currentTool == EditorTool.Select)
        {
            SelectRegionAt(pt);
            return;
        }

        if (_currentTool == EditorTool.MagicWand)
        {
            await SmartSelectAtPointAsync(pt);
            return;
        }

        if (_currentTool == EditorTool.PenTool)
        {
            // Click near first point (with >= 3 points) closes the polygon/Bézier path
            if (_penAnchors.Count >= 3 && IsNearFirstPenAnchor(controlPos))
            {
                CommitPenPath();
                return;
            }

            // Double-click also closes the path if >= 3 points
            if (e.ClickCount >= 2 && _penAnchors.Count >= 3)
            {
                CommitPenPath();
                return;
            }

            _penAnchors.Add(new PenAnchor(pt));
            _isDraggingPenHandle = true;
            SyncPenOverlay();
            _statusText.Text = $"PenTool: {_penAnchors.Count} point(s) — click to add corner, drag for Bézier curve, click first point or Enter to close.";
        }
    }

    private async Task SmartSelectAtPointAsync(Point2D clickPoint)
    {
        if (_currentPageIndex < 0 || _currentPageIndex >= _package.Manifest.Pages.Count)
            return;

        var page = _package.Manifest.Pages[_currentPageIndex];
        if (!_package.Pages.TryGetValue(page.File, out var pageBytes))
            return;

        var pageLayout = GetOrCreateCurrentPageLayout();
        if (pageLayout is null)
            return;

        var lang = _currentLanguage;
        SetBusy(true, "Tracing bubble contour & running OCR...", indeterminate: true);
        try
        {
            var (detected, recognizedText) = await Task.Run(() =>
            {
                var bubble = _pointSegmenter.SegmentAtPoint(pageBytes, clickPoint);
                if (bubble is null)
                    return ((DetectedBubble?)null, string.Empty);

                var ocrText = _ocrProvider.RecognizeText(pageBytes, bubble.Shape, lang);
                return (bubble, ocrText);
            });

            if (detected is null)
            {
                _statusText.Text = "Could not find an enclosed bubble at that click point. Try clicking inside a bubble or use DrawRect/DrawCloud.";
                return;
            }

            var regionId = GenerateUniqueRegionId(pageLayout);
            var region = new TextRegion
            {
                Id = regionId,
                Type = detected.SuggestedType,
                StyleId = detected.SuggestedType == RegionType.Caption ? "caption" : (_package.Layout.Styles.FirstOrDefault()?.Id ?? "dialogue"),
                ZIndex = pageLayout.Regions.Count + 1,
                AutoFit = true,
                Shape = detected.Shape,
                Padding = new RegionPadding(10, 14, 10, 14)
            };

            pageLayout.Regions.Add(region);
            if (!string.IsNullOrWhiteSpace(recognizedText))
                SetRegionText(region.Id, recognizedText);

            _selectedRegion = region;
            LoadSelectedRegionIntoInspector();
            RenderCurrentPage();
            _statusText.Text = string.IsNullOrWhiteSpace(recognizedText)
                ? $"Smart-traced '{region.Id}'. Click 'Clean Bubble Only' to erase original text."
                : $"Smart-traced '{region.Id}' + OCR loaded! Click 'Clean Bubble Only' to erase original ink.";
        }
        finally
        {
            SetBusy(false);
        }
    }

    private void OnCanvasPointerMoved(object? sender, PointerEventArgs e)
    {
        if (_currentTool != EditorTool.PenTool || _penAnchors.Count == 0)
            return;

        var controlPos = e.GetPosition(_canvasImage);
        if (!TryMapPointerToPage(controlPos, out var current))
            return;

        if (_isDraggingPenHandle)
        {
            var last = _penAnchors[^1];
            var dx = current.X - last.Position.X;
            var dy = current.Y - last.Position.Y;
            if (dx * dx + dy * dy > 16) // Small deadzone so a normal click stays a crisp polygon corner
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

    private void CommitPenPath()
    {
        var pageLayout = GetOrCreateCurrentPageLayout();
        if (pageLayout is null || _penAnchors.Count < 3)
        {
            ClearPenPath();
            return;
        }

        var shape = RegionOverlayControl.SamplePenPathToPolygon(_penAnchors);
        ClearPenPath();

        var regionId = GenerateUniqueRegionId(pageLayout);
        var region = new TextRegion
        {
            Id = regionId,
            Type = RegionType.Speech,
            StyleId = _package.Layout.Styles.FirstOrDefault()?.Id ?? "dialogue",
            ZIndex = pageLayout.Regions.Count + 1,
            AutoFit = true,
            Shape = shape,
            Padding = new RegionPadding(10, 14, 10, 14)
        };

        pageLayout.Regions.Add(region);
        _selectedRegion = region;
        LoadSelectedRegionIntoInspector();
        RenderCurrentPage();
        _regionTextBox.Focus();
        _statusText.Text = $"Created manual contour '{region.Id}'. Click 'OCR + Clean Bubble' or type dialogue.";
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

    private void SelectRegionAt(Point2D pt)
    {
        var pageLayout = GetOrCreateCurrentPageLayout();
        if (pageLayout is null)
            return;

        _selectedRegion = pageLayout.Regions
            .OrderByDescending(r => r.ZIndex)
            .FirstOrDefault(r => ShapeGeometry.GetBounds(r.Shape).Contains((float)pt.X, (float)pt.Y));

        LoadSelectedRegionIntoInspector();
        RenderCurrentPage();
    }

    private async Task OcrAndCleanSelectedBubbleAsync()
    {
        if (_selectedRegion is null || _currentPageIndex < 0 || _currentPageIndex >= _package.Manifest.Pages.Count)
            return;

        var page = _package.Manifest.Pages[_currentPageIndex];
        if (!_package.Pages.TryGetValue(page.File, out var bytes))
            return;

        var region = _selectedRegion;
        var lang = _currentLanguage;
        SetBusy(true, $"Running OCR & cleaning '{region.Id}'...", indeterminate: true);
        try
        {
            var (text, cleanedBytes) = await Task.Run(() =>
            {
                var recognized = _ocrProvider.RecognizeText(bytes, region.Shape, lang);
                var cleaned = _bubbleCleaner.CleanRegion(bytes, region.Shape);
                return (recognized, cleaned);
            });

            _package.Pages[page.File] = cleanedBytes;
            if (!string.IsNullOrWhiteSpace(text))
                SetRegionText(region.Id, text);

            LoadSelectedRegionIntoInspector();
            RenderCurrentPage();
            _statusText.Text = string.IsNullOrWhiteSpace(text)
                ? $"Cleaned '{region.Id}' (OCR found no text — type manually)."
                : $"OCR extracted text & cleaned '{region.Id}'.";
        }
        finally
        {
            SetBusy(false);
        }
    }

    private void CleanSelectedBubble()
    {
        if (_selectedRegion is null || _currentPageIndex < 0 || _currentPageIndex >= _package.Manifest.Pages.Count)
            return;

        var page = _package.Manifest.Pages[_currentPageIndex];
        if (!_package.Pages.TryGetValue(page.File, out var bytes))
            return;

        _package.Pages[page.File] = _bubbleCleaner.CleanRegion(bytes, _selectedRegion.Shape);
        RenderCurrentPage();
        _statusText.Text = $"Cleaned original artwork inside '{_selectedRegion.Id}'.";
    }

    private async Task AutoDetectCurrentPageAsync()
    {
        if (_currentPageIndex < 0 || _currentPageIndex >= _package.Manifest.Pages.Count)
            return;

        var page = _package.Manifest.Pages[_currentPageIndex];
        SetBusy(true, $"Analyzing & cleaning {page.Id}...", indeterminate: true);
        try
        {
            var result = await Task.Run(() => _aiPipeline.AnalyzePage(_package, page.Id, new ComicAnalysisOptions
            {
                TargetLanguage = _currentLanguage,
                CleanArtwork = true,
                RunOcr = true
            }));

            var pageLayout = GetOrCreateCurrentPageLayout();
            _selectedRegion = pageLayout?.Regions.LastOrDefault();
            LoadSelectedRegionIntoInspector();
            RenderCurrentPage();
            _statusText.Text = $"Auto-detected {result.RegionsDetected} bubble(s), OCR read {result.TextsRecognized} text(s), cleaned {result.RegionsCleaned} on {page.Id}.";
        }
        finally
        {
            SetBusy(false);
        }
    }

    private void SetBusy(bool isBusy, string? message = null, double? percent = null, bool indeterminate = false)
    {
        _importBtn.IsEnabled = !isBusy;
        _openBtn.IsEnabled = !isBusy;
        _saveBtn.IsEnabled = !isBusy;
        _autoDetectBtn.IsEnabled = !isBusy;
        _progressBar.IsVisible = isBusy;
        _progressBar.IsIndeterminate = isBusy && indeterminate;
        if (percent.HasValue)
            _progressBar.Value = Math.Clamp(percent.Value, 0, 100);
        if (!string.IsNullOrWhiteSpace(message))
            _statusText.Text = message;
    }

    private void DeleteSelectedRegion()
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
        _statusText.Text = $"Deleted region '{id}'.";
    }

    private void LoadSelectedRegionIntoInspector()
    {
        _suppressUiEvents = true;
        try
        {
            RefreshRegionsList();

            var hasRegion = _selectedRegion is not null;
            _regionIdBox.IsEnabled = hasRegion;
            _renameRegionIdBtn.IsEnabled = hasRegion;
            _regionTypeCombo.IsEnabled = hasRegion;
            _regionStyleCombo.IsEnabled = hasRegion;
            _regionFontCombo.IsEnabled = hasRegion;
            _fontSizeSlider.IsEnabled = hasRegion;
            _fontSizeBox.IsEnabled = hasRegion;
            _rotationSlider.IsEnabled = hasRegion;
            _rotationBox.IsEnabled = hasRegion;
            _autoFitCheck.IsEnabled = hasRegion;
            _regionTextBox.IsEnabled = hasRegion;
            _ocrAndCleanBtn.IsEnabled = hasRegion;
            _cleanBubbleBtn.IsEnabled = hasRegion;
            _deleteRegionBtn.IsEnabled = hasRegion;

            if (_selectedRegion is null)
            {
                _regionIdBox.Text = string.Empty;
                _regionTextBox.Text = string.Empty;
                _fontSizeSlider.Value = 0;
                _fontSizeBox.Text = "0";
                _rotationSlider.Value = 0;
                _rotationBox.Text = "0";
                return;
            }

            _regionIdBox.Text = _selectedRegion.Id;
            _regionTypeCombo.SelectedItem = _selectedRegion.Type;
            _regionStyleCombo.SelectedItem = _selectedRegion.StyleId;
            _rotationSlider.Value = Math.Clamp(_selectedRegion.Rotation, -180, 180);
            _rotationBox.Text = Math.Round(_selectedRegion.Rotation).ToString(System.Globalization.CultureInfo.InvariantCulture);
            _autoFitCheck.IsChecked = _selectedRegion.AutoFit;

            var entry = FindLocaleEntry(_selectedRegion.Id);
            _regionTextBox.Text = entry?.Content ?? string.Empty;
            var fontSizeVal = entry?.FontSize ?? 0;
            _fontSizeSlider.Value = Math.Clamp(fontSizeVal, _fontSizeSlider.Minimum, _fontSizeSlider.Maximum);
            _fontSizeBox.Text = Math.Round(fontSizeVal).ToString(System.Globalization.CultureInfo.InvariantCulture);

            if (_regionFontCombo.ItemsSource is IEnumerable<FontChoice> choices)
            {
                _regionFontCombo.SelectedItem = choices.FirstOrDefault(
                    c => string.Equals(c.FontId, entry?.FontId, StringComparison.OrdinalIgnoreCase))
                    ?? choices.FirstOrDefault();
            }
        }
        finally
        {
            _suppressUiEvents = false;
        }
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

            var items = pageLayout.Regions.Select(r =>
            {
                var txt = FindLocaleEntry(r.Id)?.Content ?? string.Empty;
                var preview = txt.Length > 22 ? txt[..22] + "…" : txt;
                return string.IsNullOrWhiteSpace(preview) ? $"{r.Id}" : $"{r.Id}: {preview}";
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

    private void RenameSelectedRegionId()
    {
        var pageLayout = GetOrCreateCurrentPageLayout();
        if (_selectedRegion is null || pageLayout is null)
            return;

        var newId = (_regionIdBox.Text ?? string.Empty).Trim();
        var oldId = _selectedRegion.Id;
        if (string.IsNullOrWhiteSpace(newId) || string.Equals(newId, oldId, StringComparison.Ordinal))
            return;

        var duplicate = _package.Layout.Pages
            .SelectMany(p => p.Regions)
            .Any(r => !ReferenceEquals(r, _selectedRegion) && string.Equals(r.Id, newId, StringComparison.OrdinalIgnoreCase));

        if (duplicate)
        {
            _statusText.Text = $"Region ID '{newId}' already exists. Choose a unique ID.";
            _regionIdBox.Text = oldId;
            return;
        }

        _selectedRegion.Id = newId;
        foreach (var locale in _package.Locales.Values)
        {
            foreach (var entry in locale.Entries)
            {
                if (string.Equals(entry.RegionId, oldId, StringComparison.OrdinalIgnoreCase))
                    entry.RegionId = newId;
            }
        }

        RefreshRegionsList();
        RenderCurrentPage();
        _statusText.Text = $"Renamed contour & linked texts from '{oldId}' to '{newId}'.";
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

    private void RefreshFontCombo()
    {
        var choices = new List<FontChoice>
        {
            new(null, "(Style default)", IsBuiltIn: false)
        };

        var builtInIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var builtIn in ComicFontCatalog.BuiltInFonts)
        {
            builtInIds.Add(builtIn.Id);
            choices.Add(new FontChoice(builtIn.Id, $"{builtIn.DisplayName} ({builtIn.Category})", IsBuiltIn: true));
        }

        foreach (var custom in _package.Manifest.Fonts)
        {
            if (!builtInIds.Contains(custom.Id))
                choices.Add(new FontChoice(custom.Id, $"{custom.Family} [Imported]", IsBuiltIn: false));
        }

        _regionFontCombo.ItemsSource = choices;
        _regionFontCombo.DisplayMemberBinding = new Avalonia.Data.Binding(nameof(FontChoice.Label));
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

            _suppressUiEvents = true;
            try
            {
                RefreshFontCombo();
                if (_selectedRegion is not null)
                {
                    var localeEntry = GetOrCreateLocaleEntry(_selectedRegion.Id);
                    localeEntry.FontId = entry.Id;
                }
            }
            finally
            {
                _suppressUiEvents = false;
            }

            LoadSelectedRegionIntoInspector();
            RenderCurrentPage();
            _statusText.Text = $"Imported & embedded custom font '{entry.Family}' ({entry.File}).";
        }
        catch (Exception ex)
        {
            _statusText.Text = $"Font import error: {ex.Message}";
        }
    }

    private LocaleEntry? FindLocaleEntry(string regionId)
    {
        if (!_package.Locales.TryGetValue(_currentLanguage, out var locale))
            return null;

        return locale.Entries.FirstOrDefault(e => string.Equals(e.RegionId, regionId, StringComparison.OrdinalIgnoreCase));
    }

    private LocaleEntry GetOrCreateLocaleEntry(string regionId)
    {
        if (!_package.Locales.TryGetValue(_currentLanguage, out var locale))
        {
            locale = new ComicLocale { Language = _currentLanguage };
            _package.Locales[_currentLanguage] = locale;
        }

        var entry = locale.Entries.FirstOrDefault(e => string.Equals(e.RegionId, regionId, StringComparison.OrdinalIgnoreCase));
        if (entry is null)
        {
            entry = new LocaleEntry { RegionId = regionId };
            locale.Entries.Add(entry);
        }
        return entry;
    }

    private void SetRegionText(string regionId, string content)
    {
        GetOrCreateLocaleEntry(regionId).Content = content;
    }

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
        var x = Math.Clamp(pointerPos.X / bounds.Width * page.Width, 0, page.Width);
        var y = Math.Clamp(pointerPos.Y / bounds.Height * page.Height, 0, page.Height);
        pagePoint = new Point2D(x, y);
        return true;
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

        var options = new ComicRenderOptions
        {
            ShowRegionOutlines = false,
            HideText = _toggleTextBtn.IsChecked == true
        };

        _renderer.RenderPage(canvas, new SKSize(targetW, targetH), artwork, page, pageLayout, _package.Layout, locale, fontCache, options);

        using var img = SKImage.FromBitmap(bitmap);
        using var png = img.Encode(SKEncodedImageFormat.Png, 100);
        using var ms = new MemoryStream(png.ToArray());

        var prev = _canvasImage.Source as IDisposable;
        _canvasImage.Source = new Bitmap(ms);
        prev?.Dispose();

        _baseCanvasWidth = Math.Min(900, Math.Max(500, page.Width));
        _baseCanvasHeight = _baseCanvasWidth * ((double)page.Height / page.Width);
        ApplyZoom();

        // Sync animated marching ants overlay
        _regionOverlay.PageWidth = page.Width;
        _regionOverlay.PageHeight = page.Height;
        _regionOverlay.Regions = pageLayout?.Regions ?? [];
        _regionOverlay.SelectedRegion = _selectedRegion;
        _regionOverlay.ShowOutlines = _previewCheck.IsChecked != true;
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

    private void ApplyZoom()
    {
        _canvasHost.Width = _baseCanvasWidth * _zoomFactor;
        _canvasHost.Height = _baseCanvasHeight * _zoomFactor;
        _zoomResetBtn.Content = $"{Math.Round(_zoomFactor * 100)}%";
        _regionOverlay.InvalidateVisual();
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

        SetBusy(true, "Starting import...", indeterminate: true);
        var progress = new Progress<ImportProgress>(p =>
        {
            Dispatcher.UIThread.Post(() =>
            {
                if (p.TotalPages > 0)
                {
                    var pct = (double)p.CurrentPage / p.TotalPages * 100.0;
                    SetBusy(true, p.Message, percent: pct, indeterminate: false);
                }
                else
                {
                    SetBusy(true, p.Message, indeterminate: true);
                }
            });
        });

        try
        {
            var pkg = await Task.Run(() => paths.Count == 1
                ? ComicImporter.ImportFromPath(paths[0], progress: progress)
                : ComicImporter.ImportFromImageFiles(paths, Path.GetFileNameWithoutExtension(paths[0]), progress: progress));

            LoadPackage(pkg);
            _statusText.Text = $"Imported {pkg.Manifest.Pages.Count} page(s).";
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
        Foreground = Brushes.Gray,
        Margin = new Thickness(12, 10, 12, 6)
    };

    private static ComicPackage CreateBlankPackage()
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
                Metadata = new ComicMetadata { Title = "New Comic", DefaultLanguage = "it", CoverPage = "p001" },
                Languages = [new LanguageEntry { Code = "it", Name = "Italiano", File = "locales/it.xml" }],
                Pages = [new PageEntry { Id = "p001", File = "pages/001.webp", Width = 900, Height = 1260 }]
            },
            Layout = new ComicLayout
            {
                Styles =
                [
                    new TextStyle { Id = "dialogue", FontId = "comic-neue", FontSize = 32, MinFontSize = 14, MaxFontSize = 42, Color = "#111111", Uppercase = true },
                    new TextStyle { Id = "caption", FontId = "patrick-hand", FontSize = 26, Color = "#111111", Italic = true },
                    new TextStyle { Id = "sfx", FontId = "bangers", FontSize = 72, Color = "#FF2200", StrokeColor = "#FFFFFF", StrokeWidth = 6, Bold = true, Uppercase = true }
                ],
                Pages = [new PageLayout { PageId = "p001" }]
            }
        };
        ComicFontCatalog.EnsureBuiltInFontEmbedded(pkg, "comic-neue");
        ComicFontCatalog.EnsureBuiltInFontEmbedded(pkg, "patrick-hand");
        ComicFontCatalog.EnsureBuiltInFontEmbedded(pkg, "bangers");
        pkg.Locales["it"] = new ComicLocale { Language = "it" };
        pkg.Pages["pages/001.webp"] = bytes;
        return pkg;
    }
}
