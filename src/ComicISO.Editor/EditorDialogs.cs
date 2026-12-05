using ComicISO.UI;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using ComicISO.AI;
using ComicISO.Format;
using ComicISO.Format.Models;

namespace ComicISO.Editor;

public enum CloseDecision
{
    Cancel,
    KeepPending,
    DiscardAndExit
}

/// <summary>
/// Clean dark-themed modal dialogs for session resume, exit confirmation,
/// adding languages, and configuring per-RegionType font presets.
/// </summary>
public static class EditorDialogs
{
    public static async Task<bool> ShowResumePendingDialogAsync(Window owner, EditorSessionState state)
    {
        var result = true;
        var dlg = CreateBaseDialog("Progetto pendente trovato", 470, 210);

        var title = string.IsNullOrWhiteSpace(state.Title) ? "Senza titolo" : state.Title;
        var msg = new TextBlock
        {
            Text = $"È presente un progetto pendente:\n\"{title}\" (pagina {state.CurrentPageIndex + 1}, lingua '{state.CurrentLanguage}').\n\nVuoi riprendere esattamente da dove avevi lasciato oppure scartarlo e iniziare da zero?",
            TextWrapping = TextWrapping.Wrap,
            Foreground = Brushes.WhiteSmoke,
            FontSize = 13
        };

        var resumeBtn = new Button { Content = "Riprendi progetto", Background = new SolidColorBrush(Color.Parse("#547EE8")), Foreground = Brushes.White };
        resumeBtn.Click += (_, _) => { result = true; dlg.Close(); };

        var discardBtn = new Button { Content = "Scarta e inizia nuovo" };
        discardBtn.Click += (_, _) => { result = false; dlg.Close(); };

        dlg.Content = BuildDialogLayout(msg, discardBtn, resumeBtn);
        await dlg.ShowDialog(owner);
        return result;
    }

    public static async Task<CloseDecision> ShowCloseDecisionDialogAsync(Window owner, string projectTitle)
    {
        var decision = CloseDecision.Cancel;
        var dlg = CreateBaseDialog("Chiusura ComicISO Editor", 480, 200);

        var title = string.IsNullOrWhiteSpace(projectTitle) ? "Progetto corrente" : projectTitle;
        var msg = new TextBlock
        {
            Text = $"Prima di chiudere \"{title}\":\nVuoi mantenere il progetto in sospeso (tavole, contorni, testi e pagina corrente) per riprenderlo al prossimo avvio, oppure scartarlo?",
            TextWrapping = TextWrapping.Wrap,
            Foreground = Brushes.WhiteSmoke,
            FontSize = 13
        };

        var cancelBtn = new Button { Content = "Annulla" };
        cancelBtn.Click += (_, _) => { decision = CloseDecision.Cancel; dlg.Close(); };

        var discardBtn = new Button { Content = "Scarta ed esci", Background = new SolidColorBrush(Color.Parse("#75445C")), Foreground = Brushes.White };
        discardBtn.Click += (_, _) => { decision = CloseDecision.DiscardAndExit; dlg.Close(); };

        var keepBtn = new Button { Content = "Mantieni progetto", Background = new SolidColorBrush(Color.Parse("#547EE8")), Foreground = Brushes.White };
        keepBtn.Click += (_, _) => { decision = CloseDecision.KeepPending; dlg.Close(); };

        dlg.Content = BuildDialogLayout(msg, cancelBtn, discardBtn, keepBtn);
        await dlg.ShowDialog(owner);
        return decision;
    }

    public static async Task<(string Code, string Name)?> ShowSelectComicLanguageDialogAsync(
        Window owner,
        string dialogTitle = "Lingua originale del fumetto")
    {
        (string Code, string Name)? result = null;
        var dlg = CreateBaseDialog(dialogTitle, 420, 250);

        var presets = new (string Code, string Name)[]
        {
            ("it", "Italiano"),
            ("en", "English"),
            ("fr", "Français"),
            ("es", "Español"),
            ("de", "Deutsch"),
            ("ja", "日本語"),
            ("pt", "Português")
        };

        var combo = new ComboBox
        {
            ItemsSource = presets.Select(p => $"{p.Name} ({p.Code})").ToList(),
            SelectedIndex = 0,
            HorizontalAlignment = HorizontalAlignment.Stretch
        };

        var customBox = new TextBox
        {
            PlaceholderText = "Oppure codice BCP-47 personalizzato (es. ko, zh, nl)"
        };

        var body = new StackPanel
        {
            Spacing = 8,
            Children =
            {
                new TextBlock
                {
                    Text = "Seleziona la lingua originale in cui è scritto il fumetto.\nVerrà usata per l'OCR e come lingua di partenza per tutte le traduzioni:",
                    TextWrapping = TextWrapping.Wrap,
                    Foreground = Brushes.WhiteSmoke,
                    FontSize = 12
                },
                combo,
                customBox
            }
        };

        var cancelBtn = new Button { Content = "Annulla" };
        cancelBtn.Click += (_, _) => dlg.Close();

        var okBtn = new Button { Content = "Conferma", Background = new SolidColorBrush(Color.Parse("#547EE8")), Foreground = Brushes.White };
        okBtn.Click += (_, _) =>
        {
            var custom = (customBox.Text ?? string.Empty).Trim().ToLowerInvariant();
            if (!string.IsNullOrWhiteSpace(custom))
            {
                result = (custom, custom.ToUpperInvariant());
            }
            else if (combo.SelectedIndex >= 0 && combo.SelectedIndex < presets.Length)
            {
                result = presets[combo.SelectedIndex];
            }
            dlg.Close();
        };

        dlg.Content = BuildDialogLayout(body, cancelBtn, okBtn);
        await dlg.ShowDialog(owner);
        return result;
    }

    public static async Task<(string Code, string Name)?> ShowAddLanguageDialogAsync(Window owner)
    {
        (string Code, string Name)? result = null;
        var dlg = CreateBaseDialog("Aggiungi lingua", 380, 220);

        var codeBox = new TextBox { PlaceholderText = "es. en, es, fr, de, ja" };
        var nameBox = new TextBox { PlaceholderText = "es. English, Español, Français" };

        var body = new StackPanel
        {
            Spacing = 8,
            Children =
            {
                new TextBlock { Text = "Codice lingua (BCP-47):", Foreground = StudioTheme.Secondary, FontSize = 12 },
                codeBox,
                new TextBlock { Text = "Nome visualizzato (opzionale):", Foreground = StudioTheme.Secondary, FontSize = 12 },
                nameBox
            }
        };

        var cancelBtn = new Button { Content = "Annulla" };
        cancelBtn.Click += (_, _) => dlg.Close();

        var okBtn = new Button { Content = "Aggiungi", Background = new SolidColorBrush(Color.Parse("#547EE8")), Foreground = Brushes.White };
        okBtn.Click += (_, _) =>
        {
            var code = (codeBox.Text ?? string.Empty).Trim().ToLowerInvariant();
            if (!string.IsNullOrWhiteSpace(code))
            {
                result = (code, (nameBox.Text ?? string.Empty).Trim());
                dlg.Close();
            }
        };

        dlg.Content = BuildDialogLayout(body, cancelBtn, okBtn);
        await dlg.ShowDialog(owner);
        return result;
    }

    public static async Task<bool> ShowPresetsDialogAsync(
        Window owner,
        ComicPackage package,
        Dictionary<RegionType, string> presets)
    {
        var saved = false;
        var dlg = CreateBaseDialog("Font Preset per tipo di fumetto", 460, 390);

        var fontItems = new List<(string Id, string Label)>();
        var builtInIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var b in ComicFontCatalog.BuiltInFonts)
        {
            builtInIds.Add(b.Id);
            fontItems.Add((b.Id, $"{b.DisplayName} ({b.Category})"));
        }
        foreach (var custom in package.Manifest.Fonts)
        {
            if (!builtInIds.Contains(custom.Id))
                fontItems.Add((custom.Id, $"{custom.Family} [Imported]"));
        }

        var combos = new Dictionary<RegionType, ComboBox>();
        var stack = new StackPanel { Spacing = 8 };
        stack.Children.Add(new TextBlock
        {
            Text = "Associa un font predefinito a ciascun tipo di bolla (la grandezza rimane dinamica per ogni contorno):",
            TextWrapping = TextWrapping.Wrap,
            Foreground = StudioTheme.Secondary,
            FontSize = 12,
            Margin = new Thickness(0, 0, 0, 6)
        });

        foreach (var rt in Enum.GetValues<RegionType>())
        {
            var combo = new ComboBox
            {
                ItemsSource = fontItems.Select(f => f.Label).ToList(),
                HorizontalAlignment = HorizontalAlignment.Stretch
            };

            var currentId = presets.TryGetValue(rt, out var id) ? id : "comic-neue";
            var idx = fontItems.FindIndex(f => string.Equals(f.Id, currentId, StringComparison.OrdinalIgnoreCase));
            combo.SelectedIndex = idx >= 0 ? idx : 0;
            combos[rt] = combo;

            var row = new Grid { ColumnDefinitions = new ColumnDefinitions("110,*") };
            var lbl = new TextBlock { Text = rt.ToString(), VerticalAlignment = Avalonia.Layout.VerticalAlignment.Center, Foreground = Brushes.White };
            Grid.SetColumn(lbl, 0);
            Grid.SetColumn(combo, 1);
            row.Children.Add(lbl);
            row.Children.Add(combo);
            stack.Children.Add(row);
        }

        var cancelBtn = new Button { Content = "Annulla" };
        cancelBtn.Click += (_, _) => dlg.Close();

        var saveBtn = new Button { Content = "Salva Preset", Background = new SolidColorBrush(Color.Parse("#547EE8")), Foreground = Brushes.White };
        saveBtn.Click += (_, _) =>
        {
            foreach (var (rt, combo) in combos)
            {
                if (combo.SelectedIndex >= 0 && combo.SelectedIndex < fontItems.Count)
                    presets[rt] = fontItems[combo.SelectedIndex].Id;
            }
            saved = true;
            dlg.Close();
        };

        dlg.Content = BuildDialogLayout(stack, cancelBtn, saveBtn);
        await dlg.ShowDialog(owner);
        return saved;
    }

    public static async Task<bool> ShowTranslationSettingsDialogAsync(
        Window owner,
        TranslationSettings settings)
    {
        var saved = false;
        var dlg = CreateBaseDialog("Impostazioni Traduzione", 490, 440);

        var providerCombo = new ComboBox
        {
            ItemsSource = Enum.GetValues<TranslationProviderKind>(),
            SelectedItem = settings.Provider,
            HorizontalAlignment = HorizontalAlignment.Stretch
        };
        var sourceLangBox = new TextBox { Text = settings.SourceLanguage, PlaceholderText = "es. it, en, fr, ja" };
        var endpointBox = new TextBox { Text = settings.EndpointUrl, PlaceholderText = "http://localhost:11434/v1/chat/completions" };
        var modelBox = new TextBox { Text = settings.ModelName, PlaceholderText = "llama3.2 / gpt-4o-mini / gemini-2.5-flash" };
        var apiKeyBox = new TextBox { Text = settings.ApiKey, PasswordChar = '•', PlaceholderText = "Opzionale (richiesta per DeepL / OpenAI / Gemini)" };
        var deepLFreeCheck = new CheckBox { Content = "Usa DeepL Free API (api-free.deepl.com)", IsChecked = settings.UseDeepLFreeApi };

        var hintText = new TextBlock
        {
            Text = "• FreeMyMemory: pronto subito senza API key.\n• OpenAiCompatible: perfetto per Ollama locale o OpenAI/Gemini (dialoghi naturali).\n• DeepL: altissima qualità su lingue europee.",
            TextWrapping = TextWrapping.Wrap,
            Foreground = StudioTheme.Muted,
            FontSize = 11
        };

        var stack = new StackPanel
        {
            Spacing = 7,
            Children =
            {
                new TextBlock { Text = "Provider di traduzione:", Foreground = StudioTheme.Secondary, FontSize = 12 },
                providerCombo,
                new TextBlock { Text = "Lingua sorgente predefinita (BCP-47):", Foreground = StudioTheme.Secondary, FontSize = 12 },
                sourceLangBox,
                new TextBlock { Text = "Endpoint URL (per OpenAI / Ollama / Gemini):", Foreground = StudioTheme.Secondary, FontSize = 12 },
                endpointBox,
                new TextBlock { Text = "Modello LLM (per OpenAI / Ollama / Gemini):", Foreground = StudioTheme.Secondary, FontSize = 12 },
                modelBox,
                new TextBlock { Text = "API Key (DeepL / OpenAI / Gemini):", Foreground = StudioTheme.Secondary, FontSize = 12 },
                apiKeyBox,
                deepLFreeCheck,
                hintText
            }
        };

        var cancelBtn = new Button { Content = "Annulla" };
        cancelBtn.Click += (_, _) => dlg.Close();

        var saveBtn = new Button { Content = "Salva", Background = new SolidColorBrush(Color.Parse("#547EE8")), Foreground = Brushes.White };
        saveBtn.Click += (_, _) =>
        {
            if (providerCombo.SelectedItem is TranslationProviderKind kind)
                settings.Provider = kind;
            settings.SourceLanguage = string.IsNullOrWhiteSpace(sourceLangBox.Text) ? "it" : sourceLangBox.Text.Trim().ToLowerInvariant();
            settings.EndpointUrl = endpointBox.Text?.Trim() ?? string.Empty;
            settings.ModelName = modelBox.Text?.Trim() ?? string.Empty;
            settings.ApiKey = apiKeyBox.Text?.Trim() ?? string.Empty;
            settings.UseDeepLFreeApi = deepLFreeCheck.IsChecked == true;
            ComicTranslator.SaveSettings(settings);
            saved = true;
            dlg.Close();
        };

        dlg.Content = BuildDialogLayout(new ScrollViewer { Content = stack }, cancelBtn, saveBtn);
        await dlg.ShowDialog(owner);
        return saved;
    }

    private static Window CreateBaseDialog(string title, double width, double height) => new()
    {
        Title = title,
        Width = width,
        Height = height,
        CanResize = false,
        WindowStartupLocation = WindowStartupLocation.CenterOwner,
        Background = new SolidColorBrush(Color.Parse("#131D30"))
    };

    private static Control BuildDialogLayout(Control body, params Button[] buttons)
    {
        var buttonBar = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            HorizontalAlignment = HorizontalAlignment.Right,
            Spacing = 8
        };
        foreach (var btn in buttons)
            buttonBar.Children.Add(btn);

        var dock = new DockPanel { Margin = new Thickness(18) };
        DockPanel.SetDock(buttonBar, Dock.Bottom);
        buttonBar.Margin = new Thickness(0, 14, 0, 0);
        dock.Children.Add(buttonBar);
        dock.Children.Add(body);
        return dock;
    }
}
