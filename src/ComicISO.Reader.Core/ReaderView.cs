using Avalonia;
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
    private readonly CheckBox _outlinesCheck;

    private ComicArchiveReader? _archiveReader;
    private int _currentPageIndex;
    private string _currentLanguage = string.Empty;
    private bool _suppressSelectionEvents;

    public ReaderView(string? initialFilePath = null)
    {
        Focusable = true;
        Background = new SolidColorBrush(Color.Parse("#181A1F"));

        var openButton = new Button { Content = "Open .ciso" };
        openButton.Click += async (_, _) => await OpenFileAsync();

        var demoButton = new Button { Content = "Demo" };
        demoButton.Click += (_, _) => LoadDemo();

        var prevButton = new Button { Content = "◀ Prev" };
        prevButton.Click += (_, _) => Navigate(-1);

        var nextButton = new Button { Content = "Next ▶" };
        nextButton.Click += (_, _) => Navigate(+1);

        _languageCombo = new ComboBox { MinWidth = 140, PlaceholderText = "Language" };
        _languageCombo.SelectionChanged += (_, _) =>
        {
            if (_suppressSelectionEvents)
                return;

            if (_languageCombo.SelectedItem is LanguageEntry lang)
            {
                _currentLanguage = lang.Code;
                RenderCurrentPage();
            }
        };

        _fontScaleSlider = new Slider
        {
            Minimum = 0.7,
            Maximum = 1.5,
            Value = 1.0,
            Width = 110,
            VerticalAlignment = LayoutVerticalAlignment.Center
        };
        _fontScaleSlider.PropertyChanged += (_, e) =>
        {
            if (e.Property == RangeBase.ValueProperty)
                RenderCurrentPage();
        };

        _outlinesCheck = new CheckBox
        {
            Content = "Regions",
            VerticalAlignment = LayoutVerticalAlignment.Center
        };
        _outlinesCheck.IsCheckedChanged += (_, _) => RenderCurrentPage();

        _titleText = new TextBlock
        {
            VerticalAlignment = LayoutVerticalAlignment.Center,
            FontWeight = FontWeight.SemiBold,
            Foreground = Brushes.White,
            Margin = new Thickness(8, 0)
        };

        _pageStatusText = new TextBlock
        {
            VerticalAlignment = LayoutVerticalAlignment.Center,
            Foreground = Brushes.LightGray,
            Margin = new Thickness(8, 0)
        };

        var toolbar = new Border
        {
            Background = new SolidColorBrush(Color.Parse("#23262E")),
            Padding = new Thickness(12, 8),
            Child = new WrapPanel
            {
                Orientation = Orientation.Horizontal,
                ItemSpacing = 8,
                LineSpacing = 6,
                Children =
                {
                    openButton,
                    demoButton,
                    _titleText,
                    prevButton,
                    _pageStatusText,
                    nextButton,
                    new TextBlock { Text = "Lang:", VerticalAlignment = LayoutVerticalAlignment.Center, Foreground = Brushes.LightGray, Margin = new Thickness(8, 0, 0, 0) },
                    _languageCombo,
                    new TextBlock { Text = "Text:", VerticalAlignment = LayoutVerticalAlignment.Center, Foreground = Brushes.LightGray, Margin = new Thickness(8, 0, 0, 0) },
                    _fontScaleSlider,
                    _outlinesCheck
                }
            }
        };

        _pageImage = new Image
        {
            Stretch = Stretch.Uniform,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = LayoutVerticalAlignment.Center
        };

        var viewer = new ScrollViewer
        {
            HorizontalScrollBarVisibility = ScrollBarVisibility.Auto,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            Content = new Border
            {
                Padding = new Thickness(16),
                Child = _pageImage
            }
        };

        var root = new DockPanel();
        DockPanel.SetDock(toolbar, Dock.Top);
        root.Children.Add(toolbar);
        root.Children.Add(viewer);

        Content = root;

        KeyDown += (_, e) =>
        {
            if (e.Key == Key.Right || e.Key == Key.PageDown)
                Navigate(+1);
            else if (e.Key == Key.Left || e.Key == Key.PageUp)
                Navigate(-1);
        };

        if (!string.IsNullOrWhiteSpace(initialFilePath) && File.Exists(initialFilePath))
            LoadFile(initialFilePath);
        else
            LoadDemo();
    }

    public void LoadFile(string filePath)
    {
        var reader = ComicArchiveReader.Open(filePath);
        SetArchiveReader(reader);
    }

    public void LoadDemo()
    {
        var stream = DemoComicBuilder.BuildDemoStream();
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
            Title = "Open ComicISO Archive",
            AllowMultiple = false,
            FileTypeFilter =
            [
                new FilePickerFileType("ComicISO Archive") { Patterns = ["*.ciso"] },
                FilePickerFileTypes.All
            ]
        });

        if (files.Count == 0)
            return;

        await using var sourceStream = await files[0].OpenReadAsync();
        var ms = new MemoryStream();
        await sourceStream.CopyToAsync(ms);
        ms.Position = 0;

        SetArchiveReader(ComicArchiveReader.Open(ms, leaveOpen: false));
    }

    private void SetArchiveReader(ComicArchiveReader reader)
    {
        _archiveReader?.Dispose();
        _archiveReader = reader;
        _currentPageIndex = 0;

        _titleText.Text = string.IsNullOrWhiteSpace(reader.Manifest.Metadata.Title)
            ? "Untitled Comic"
            : reader.Manifest.Metadata.Title;

        _suppressSelectionEvents = true;
        try
        {
            _languageCombo.ItemsSource = reader.Manifest.Languages;
            _languageCombo.DisplayMemberBinding = new Avalonia.Data.Binding(nameof(LanguageEntry.Name));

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

    private void Navigate(int delta)
    {
        if (_archiveReader is null || _archiveReader.Manifest.Pages.Count == 0)
            return;

        var dir = _archiveReader.Manifest.Metadata.ReadingDirection == ReadingDirection.Rtl ? -delta : delta;
        var next = Math.Clamp(_currentPageIndex + dir, 0, _archiveReader.Manifest.Pages.Count - 1);
        if (next == _currentPageIndex)
            return;

        _currentPageIndex = next;
        RenderCurrentPage();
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
            ShowRegionOutlines = _outlinesCheck.IsChecked == true
        };

        using var skBitmap = _renderer.RenderPageToBitmap(_archiveReader, page.Id, _currentLanguage, targetWidth: 1100, options: options);
        using var skImage = SKImage.FromBitmap(skBitmap);
        using var pngData = skImage.Encode(SKEncodedImageFormat.Png, 100);
        using var pngStream = new MemoryStream(pngData.ToArray());

        var previous = _pageImage.Source as IDisposable;
        _pageImage.Source = new Bitmap(pngStream);
        previous?.Dispose();
    }
}
