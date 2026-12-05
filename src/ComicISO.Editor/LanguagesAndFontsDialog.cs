using ComicISO.UI;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform.Storage;
using ComicISO.Format;
using ComicISO.Format.Models;
using ComicISO.Rendering;
using SkiaSharp;
using LayoutVerticalAlignment = Avalonia.Layout.VerticalAlignment;

namespace ComicISO.Editor;

/// <summary>
/// Full Languages & Fonts Manager dialog:
/// - Add or delete project languages (protecting the [Original] source language)
/// - Configure Global font presets per RegionType OR per-language custom font sets (e.g., CJK/Japanese fonts!)
/// - Import custom .ttf/.otf/.woff2 fonts to embed inside the .ciso container
/// - Live SkiaSharp font preview rendered in the selected language so missing glyphs are caught immediately.
/// </summary>
public sealed class LanguagesAndFontsDialog : Window
{
    private sealed record FontPickerItem(string Id, string Label, bool IsBuiltIn, bool IsSystemFallback);

    private readonly ComicPackage _package;
    private readonly Dictionary<RegionType, string> _globalPresets;
    private readonly Dictionary<string, Dictionary<RegionType, string>> _languagePresets;

    private readonly ListBox _langList;
    private readonly Button _deleteLangBtn;
    private readonly CheckBox _useCustomLangFontsCheck;
    private readonly Dictionary<RegionType, ComboBox> _typeCombos = new();
    private readonly Image _previewImage;
    private readonly TextBlock _previewCaption;
    private readonly TextBlock _langHeader;

    private List<FontPickerItem> _fontItems = [];
    private string? _selectedLangCode;
    private RegionType _previewRegionType = RegionType.Speech;
    private bool _suppressEvents;

    public bool ChangesApplied { get; private set; }

    public LanguagesAndFontsDialog(
        ComicPackage package,
        Dictionary<RegionType, string> globalPresets,
        Dictionary<string, Dictionary<RegionType, string>> languagePresets)
    {
        _package = package;
        _globalPresets = globalPresets;
        _languagePresets = languagePresets;

        Title = "Gestione Lingue e Font";
        Width = 860;
        Height = 610;
        MinWidth = 760;
        MinHeight = 520;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        Background = new SolidColorBrush(Color.Parse("#131D30"));

        // --- LEFT COLUMN: PROJECT LANGUAGES ---
        _langList = new ListBox
        {
            Background = new SolidColorBrush(Color.Parse("#101827")),
            BorderBrush = new SolidColorBrush(Color.Parse("#29374D")),
            BorderThickness = new Thickness(1)
        };
        _langList.SelectionChanged += (_, _) =>
        {
            if (_suppressEvents) return;
            OnLanguageSelected();
        };

        var addLangBtn = new Button
        {
            Content = "+ Aggiungi Lingua",
            HorizontalAlignment = HorizontalAlignment.Stretch,
            Background = new SolidColorBrush(Color.Parse("#547EE8")),
            Foreground = Brushes.White
        };
        addLangBtn.Click += async (_, _) => await AddLanguageAsync();

        _deleteLangBtn = new Button
        {
            Content = "Elimina Lingua",
            HorizontalAlignment = HorizontalAlignment.Stretch,
            Background = new SolidColorBrush(Color.Parse("#75445C")),
            Foreground = Brushes.White
        };
        _deleteLangBtn.Click += (_, _) => DeleteSelectedLanguage();

        var importFontBtn = new Button
        {
            Content = "+ Importa Font (.ttf / .otf)",
            HorizontalAlignment = HorizontalAlignment.Stretch
        };
        importFontBtn.Click += async (_, _) => await ImportCustomFontAsync();

        var leftButtons = new StackPanel
        {
            Spacing = 6,
            Margin = new Thickness(0, 8, 0, 0),
            Children = { addLangBtn, _deleteLangBtn, new Separator { Margin = new Thickness(0, 4) }, importFontBtn }
        };

        var leftDock = new DockPanel { Margin = new Thickness(0, 0, 14, 0) };
        var leftTitle = new TextBlock { Text = "LINGUE DEL FUMETTO", FontSize = 11, FontWeight = FontWeight.SemiBold, Foreground = StudioTheme.Muted, Margin = new Thickness(0, 0, 0, 6) };
        DockPanel.SetDock(leftTitle, Dock.Top);
        DockPanel.SetDock(leftButtons, Dock.Bottom);
        leftDock.Children.Add(leftTitle);
        leftDock.Children.Add(leftButtons);
        leftDock.Children.Add(_langList);

        // --- RIGHT COLUMN: PER-LANGUAGE OR GLOBAL FONTS + LIVE PREVIEW ---
        _langHeader = new TextBlock
        {
            Text = "Font per lingua",
            FontSize = 15,
            FontWeight = FontWeight.SemiBold,
            Foreground = Brushes.White
        };

        _useCustomLangFontsCheck = new CheckBox
        {
            Content = "Usa set di font dedicato per questa lingua (es. font giapponese / CJK / personalizzato)",
            Foreground = Brushes.WhiteSmoke,
            Margin = new Thickness(0, 4, 0, 8)
        };
        _useCustomLangFontsCheck.IsCheckedChanged += (_, _) =>
        {
            if (_suppressEvents || string.IsNullOrWhiteSpace(_selectedLangCode))
                return;

            if (_useCustomLangFontsCheck.IsChecked == true)
            {
                if (!_languagePresets.ContainsKey(_selectedLangCode))
                    _languagePresets[_selectedLangCode] = new Dictionary<RegionType, string>(_globalPresets);
            }
            else
            {
                _languagePresets.Remove(_selectedLangCode);
            }

            LoadFontCombosForSelectedLanguage();
            UpdatePreview();
        };

        var typeStack = new StackPanel { Spacing = 8 };
        foreach (var rt in Enum.GetValues<RegionType>())
        {
            var regionType = rt;
            var combo = new ComboBox { HorizontalAlignment = HorizontalAlignment.Stretch };
            combo.SelectionChanged += (_, _) =>
            {
                if (_suppressEvents) return;
                OnFontComboChanged(regionType, combo);
            };
            _typeCombos[regionType] = combo;

            var previewBtn = new Button
            {
                Content = "Anteprima",
                FontSize = 11,
                Padding = new Thickness(8, 4),
                Margin = new Thickness(6, 0, 0, 0)
            };
            previewBtn.Click += (_, _) =>
            {
                _previewRegionType = regionType;
                UpdatePreview();
            };

            var row = new Grid { ColumnDefinitions = new ColumnDefinitions("95,*,Auto") };
            var lbl = new TextBlock
            {
                Text = rt.ToString(),
                VerticalAlignment = LayoutVerticalAlignment.Center,
                Foreground = StudioTheme.Secondary,
                FontWeight = FontWeight.Medium
            };
            Grid.SetColumn(lbl, 0);
            Grid.SetColumn(combo, 1);
            Grid.SetColumn(previewBtn, 2);
            row.Children.Add(lbl);
            row.Children.Add(combo);
            row.Children.Add(previewBtn);
            typeStack.Children.Add(row);
        }

        _previewCaption = new TextBlock
        {
            Text = "ANTEPRIMA FONT",
            FontSize = 11,
            FontWeight = FontWeight.SemiBold,
            Foreground = StudioTheme.Muted,
            Margin = new Thickness(0, 12, 0, 4)
        };

        _previewImage = new Image
        {
            Height = 135,
            Stretch = Stretch.Uniform,
            HorizontalAlignment = HorizontalAlignment.Stretch
        };

        var previewBorder = new Border
        {
            Background = new SolidColorBrush(Color.Parse("#0F1829")),
            BorderBrush = new SolidColorBrush(Color.Parse("#34445E")),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(8),
            Padding = new Thickness(8),
            Child = _previewImage
        };

        var rightStack = new StackPanel
        {
            Spacing = 6,
            Children =
            {
                _langHeader,
                _useCustomLangFontsCheck,
                typeStack,
                _previewCaption,
                previewBorder
            }
        };

        // --- MAIN GRID & FOOTER ---
        var mainGrid = new Grid
        {
            ColumnDefinitions = new ColumnDefinitions("245,*"),
            Margin = new Thickness(16, 16, 16, 10)
        };
        Grid.SetColumn(leftDock, 0);
        Grid.SetColumn(rightStack, 1);
        mainGrid.Children.Add(leftDock);
        mainGrid.Children.Add(rightStack);

        var closeBtn = new Button
        {
            Content = "Applica e Chiudi",
            Background = new SolidColorBrush(Color.Parse("#547EE8")),
            Foreground = Brushes.White,
            Padding = new Thickness(16, 7)
        };
        closeBtn.Click += (_, _) =>
        {
            ChangesApplied = true;
            Close();
        };

        var footer = new Border
        {
            Background = new SolidColorBrush(Color.Parse("#192338")),
            Padding = new Thickness(16, 10),
            Child = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                HorizontalAlignment = HorizontalAlignment.Right,
                Children = { closeBtn }
            }
        };

        var root = new DockPanel();
        DockPanel.SetDock(footer, Dock.Bottom);
        root.Children.Add(footer);
        root.Children.Add(mainGrid);
        Content = root;

        RebuildFontPickerItems();
        RebuildLanguageList();
    }

    private void RebuildFontPickerItems()
    {
        var items = new List<FontPickerItem>();
        var builtInIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var b in ComicFontCatalog.BuiltInFonts)
        {
            builtInIds.Add(b.Id);
            items.Add(new FontPickerItem(b.Id, $"{b.DisplayName} ({b.Category})", IsBuiltIn: true, IsSystemFallback: false));
        }

        foreach (var custom in _package.Manifest.Fonts)
        {
            if (!builtInIds.Contains(custom.Id))
                items.Add(new FontPickerItem(custom.Id, $"{custom.Family} [Importato]", IsBuiltIn: false, IsSystemFallback: false));
        }

        // System Unicode/CJK fonts so Japanese / Korean / Chinese / Arabic render cleanly out of the box
        items.Add(new FontPickerItem("sys:Yu Gothic", "System: Yu Gothic (日本語 / CJK)", IsBuiltIn: false, IsSystemFallback: true));
        items.Add(new FontPickerItem("sys:Meiryo", "System: Meiryo (日本語 / CJK)", IsBuiltIn: false, IsSystemFallback: true));
        items.Add(new FontPickerItem("sys:Segoe UI", "System: Segoe UI (Unicode)", IsBuiltIn: false, IsSystemFallback: true));
        items.Add(new FontPickerItem("sys:sans-serif", "System: Sans-Serif (Auto Unicode)", IsBuiltIn: false, IsSystemFallback: true));

        _fontItems = items;

        _suppressEvents = true;
        try
        {
            var labels = _fontItems.Select(f => f.Label).ToList();
            foreach (var combo in _typeCombos.Values)
                combo.ItemsSource = labels;
        }
        finally
        {
            _suppressEvents = false;
        }
    }

    private void RebuildLanguageList(string? selectCode = null)
    {
        _suppressEvents = true;
        try
        {
            var orig = _package.Manifest.Metadata.DefaultLanguage;
            var entries = _package.Manifest.Languages.Select(l =>
            {
                var isOrig = string.Equals(l.Code, orig, StringComparison.OrdinalIgnoreCase);
                var hasCustomFonts = _languagePresets.ContainsKey(l.Code);
                var badge = (isOrig ? " [Orig]" : "") + (hasCustomFonts ? " ★" : "");
                return $"{l.Name} ({l.Code}){badge}";
            }).ToList();

            _langList.ItemsSource = entries;

            var targetIdx = 0;
            if (!string.IsNullOrWhiteSpace(selectCode))
            {
                var found = _package.Manifest.Languages.FindIndex(l => string.Equals(l.Code, selectCode, StringComparison.OrdinalIgnoreCase));
                if (found >= 0) targetIdx = found;
            }

            if (_package.Manifest.Languages.Count > 0)
                _langList.SelectedIndex = Math.Clamp(targetIdx, 0, _package.Manifest.Languages.Count - 1);
        }
        finally
        {
            _suppressEvents = false;
        }

        OnLanguageSelected();
    }

    private void OnLanguageSelected()
    {
        var idx = _langList.SelectedIndex;
        if (idx < 0 || idx >= _package.Manifest.Languages.Count)
        {
            _selectedLangCode = null;
            _deleteLangBtn.IsEnabled = false;
            return;
        }

        var lang = _package.Manifest.Languages[idx];
        _selectedLangCode = lang.Code;

        var isOriginal = string.Equals(lang.Code, _package.Manifest.Metadata.DefaultLanguage, StringComparison.OrdinalIgnoreCase);
        _deleteLangBtn.IsEnabled = !isOriginal && _package.Manifest.Languages.Count > 1;
        _langHeader.Text = $"Font per {lang.Name} ({lang.Code.ToUpperInvariant()}){(isOriginal ? " — Lingua Originale" : "")}";

        LoadFontCombosForSelectedLanguage();
        UpdatePreview();
    }

    private void LoadFontCombosForSelectedLanguage()
    {
        if (string.IsNullOrWhiteSpace(_selectedLangCode))
            return;

        var hasCustom = _languagePresets.TryGetValue(_selectedLangCode, out var activeMap);
        var effectiveMap = hasCustom && activeMap is not null ? activeMap : _globalPresets;

        _suppressEvents = true;
        try
        {
            _useCustomLangFontsCheck.IsChecked = hasCustom;
            foreach (var (rt, combo) in _typeCombos)
            {
                var fontId = effectiveMap.TryGetValue(rt, out var id) ? id : "comic-neue";
                var idx = _fontItems.FindIndex(f => string.Equals(f.Id, fontId, StringComparison.OrdinalIgnoreCase));
                combo.SelectedIndex = idx >= 0 ? idx : 0;
            }
        }
        finally
        {
            _suppressEvents = false;
        }
    }

    private void OnFontComboChanged(RegionType rt, ComboBox combo)
    {
        if (string.IsNullOrWhiteSpace(_selectedLangCode) || combo.SelectedIndex < 0 || combo.SelectedIndex >= _fontItems.Count)
            return;

        var chosen = _fontItems[combo.SelectedIndex];
        if (chosen.IsBuiltIn)
            ComicFontCatalog.EnsureBuiltInFontEmbedded(_package, chosen.Id);

        if (_useCustomLangFontsCheck.IsChecked == true)
        {
            if (!_languagePresets.TryGetValue(_selectedLangCode, out var map))
            {
                map = new Dictionary<RegionType, string>(_globalPresets);
                _languagePresets[_selectedLangCode] = map;
            }
            map[rt] = chosen.Id;
        }
        else
        {
            _globalPresets[rt] = chosen.Id;
        }

        _previewRegionType = rt;
        RebuildLanguageList(_selectedLangCode);
        UpdatePreview();
    }

    private async Task AddLanguageAsync()
    {
        var added = await EditorDialogs.ShowSelectComicLanguageDialogAsync(this, "Aggiungi nuova lingua al fumetto");
        if (!added.HasValue)
            return;

        var code = added.Value.Code;
        var name = added.Value.Name;

        if (!_package.Manifest.Languages.Any(l => string.Equals(l.Code, code, StringComparison.OrdinalIgnoreCase)))
        {
            _package.Manifest.Languages.Add(new LanguageEntry
            {
                Code = code,
                Name = name,
                File = $"locales/{code}.xml"
            });
            _package.Locales[code] = new ComicLocale { Language = code };

            // For Japanese/CJK/Korean/Chinese, automatically enable a Unicode/CJK font set so glyphs look crisp immediately!
            if (code is "ja" or "zh" or "ko")
            {
                _languagePresets[code] = new Dictionary<RegionType, string>
                {
                    [RegionType.Speech] = "sys:Yu Gothic",
                    [RegionType.Thought] = "sys:Meiryo",
                    [RegionType.Shout] = "sys:Yu Gothic",
                    [RegionType.Caption] = "sys:Meiryo",
                    [RegionType.Sfx] = "sys:Yu Gothic"
                };
            }
        }

        RebuildLanguageList(code);
    }

    private void DeleteSelectedLanguage()
    {
        if (string.IsNullOrWhiteSpace(_selectedLangCode))
            return;

        if (string.Equals(_selectedLangCode, _package.Manifest.Metadata.DefaultLanguage, StringComparison.OrdinalIgnoreCase))
            return;

        var toRemove = _selectedLangCode;
        _package.Manifest.Languages.RemoveAll(l => string.Equals(l.Code, toRemove, StringComparison.OrdinalIgnoreCase));
        _package.Locales.Remove(toRemove);
        _languagePresets.Remove(toRemove);

        RebuildLanguageList(_package.Manifest.Metadata.DefaultLanguage);
    }

    private async Task ImportCustomFontAsync()
    {
        var files = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = "Importa Font (.ttf / .otf / .woff2)",
            AllowMultiple = false,
            FileTypeFilter =
            [
                new FilePickerFileType("Font Files") { Patterns = ["*.ttf", "*.otf", "*.woff2"] },
                FilePickerFileTypes.All
            ]
        });

        if (files.Count == 0)
            return;

        await using var stream = await files[0].OpenReadAsync();
        using var ms = new MemoryStream();
        await stream.CopyToAsync(ms);

        var entry = ComicFontCatalog.ImportCustomFont(_package, files[0].Name, ms.ToArray());
        RebuildFontPickerItems();

        // Automatically assign imported font to the previewed RegionType for quick feedback
        if (!string.IsNullOrWhiteSpace(_selectedLangCode))
        {
            if (_useCustomLangFontsCheck.IsChecked == true)
            {
                if (!_languagePresets.TryGetValue(_selectedLangCode, out var map))
                {
                    map = new Dictionary<RegionType, string>(_globalPresets);
                    _languagePresets[_selectedLangCode] = map;
                }
                map[_previewRegionType] = entry.Id;
            }
            else
            {
                _globalPresets[_previewRegionType] = entry.Id;
            }
        }

        LoadFontCombosForSelectedLanguage();
        UpdatePreview();
    }

    private void UpdatePreview()
    {
        if (string.IsNullOrWhiteSpace(_selectedLangCode))
            return;

        var map = _languagePresets.TryGetValue(_selectedLangCode, out var custom) ? custom : _globalPresets;
        var fontId = map.TryGetValue(_previewRegionType, out var id) ? id : "comic-neue";
        var fontLabel = _fontItems.FirstOrDefault(f => string.Equals(f.Id, fontId, StringComparison.OrdinalIgnoreCase))?.Label ?? fontId;

        _previewCaption.Text = $"ANTEPRIMA LIVE — {_previewRegionType} [{_selectedLangCode.ToUpperInvariant()}] • {fontLabel}";

        var sampleText = _selectedLangCode.ToLowerInvariant() switch
        {
            "ja" => "「こんにちは！このフォントで日本語がきれいに表示されます！」",
            "zh" => "「你好！这段文字用来预览漫画字体的效果！」",
            "ko" => "「안녕하세요! 만화 폰트 미리보기입니다!」",
            "en" => "Hey! Watch out — this comic font looks awesome!",
            "es" => "¡Oye! ¡Cuidado, esta fuente de cómic se ve genial!",
            "fr" => "Hé ! Attention — cette police de BD est superbe !",
            "de" => "Hey! Pass auf — diese Comic-Schrift sieht toll aus!",
            _ => "Ehi! Attento — questo font da fumetto si legge benissimo!"
        };

        using var typeface = ResolvePreviewTypeface(fontId, sampleText);
        using var surface = SKSurface.Create(new SKImageInfo(560, 128, SKColorType.Rgba8888, SKAlphaType.Opaque));
        var c = surface.Canvas;
        c.Clear(new SKColor(248, 248, 250));

        // Draw speech bubble frame for realistic comic preview
        using var bubbleStroke = new SKPaint { Color = SKColors.Black, Style = SKPaintStyle.Stroke, StrokeWidth = 3, IsAntialias = true };
        c.DrawRoundRect(new SKRect(12, 12, 548, 116), 24, 24, bubbleStroke);

        using var font = new SKFont(typeface, 24) { Subpixel = true, Edging = SKFontEdging.Antialias };
        using var textPaint = new SKPaint
        {
            Color = _previewRegionType == RegionType.Sfx ? new SKColor(235, 45, 20) : new SKColor(20, 20, 24),
            IsAntialias = true
        };

        // Fit preview text cleanly inside the bubble
        var measured = font.MeasureText(sampleText);
        if (measured > 500)
            font.Size = MathF.Max(14f, 24f * (500f / measured));

        var y = 64 + font.Size * 0.35f;
        c.DrawText(sampleText, 280, y, SKTextAlign.Center, font, textPaint);

        using var snap = surface.Snapshot();
        using var png = snap.Encode(SKEncodedImageFormat.Png, 100);
        using var ms = new MemoryStream(png.ToArray());

        var prev = _previewImage.Source as IDisposable;
        _previewImage.Source = new Bitmap(ms);
        prev?.Dispose();
    }

    private SKTypeface ResolvePreviewTypeface(string fontId, string sampleText)
    {
        SKTypeface? primary = null;
        if (fontId.StartsWith("sys:", StringComparison.OrdinalIgnoreCase))
        {
            var fam = fontId[4..];
            primary = SKTypeface.FromFamilyName(fam) ?? SKTypeface.Default;
        }
        else
        {
            var entry = _package.Manifest.Fonts.FirstOrDefault(f => string.Equals(f.Id, fontId, StringComparison.OrdinalIgnoreCase));
            if (entry?.File is not null && _package.Fonts.TryGetValue(entry.File, out var bytes))
                primary = SKTypeface.FromData(SKData.CreateCopy(bytes));
            else
            {
                var builtIn = ComicFontCatalog.LoadBuiltInFontBytes(fontId);
                if (builtIn is not null)
                    primary = SKTypeface.FromData(SKData.CreateCopy(builtIn));
            }
        }

        primary ??= SKTypeface.Default;
        using var check = new SKFont(primary, 24);
        if (check.ContainsGlyphs(sampleText))
            return primary;

        foreach (var rune in sampleText.EnumerateRunes())
        {
            if (System.Text.Rune.IsWhiteSpace(rune))
                continue;
            if (check.GetGlyph(rune.Value) == 0)
            {
                var fallback = SKFontManager.Default.MatchCharacter(rune.Value);
                if (fallback is not null)
                {
                    if (!ReferenceEquals(primary, SKTypeface.Default))
                        primary.Dispose();
                    return fallback;
                }
            }
        }

        return primary;
    }
}
