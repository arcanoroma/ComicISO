using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Styling;
using Avalonia.Themes.Fluent;

namespace ComicISO.Editor;

public sealed class App : Application
{
    public override void Initialize()
    {
        Styles.Add(new FluentTheme());
        RequestedThemeVariant = ThemeVariant.Dark;
    }

    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            var initialFile = desktop.Args is { Length: > 0 } ? desktop.Args[0] : null;
            desktop.MainWindow = new EditorWindow(initialFile);
        }

        base.OnFrameworkInitializationCompleted();
    }
}
