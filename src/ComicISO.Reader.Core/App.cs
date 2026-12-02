using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Styling;
using Avalonia.Themes.Fluent;

namespace ComicISO.Reader.Core;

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
            desktop.MainWindow = new Window
            {
                Title = "ComicISO Reader",
                Width = 1080,
                Height = 820,
                Content = new ReaderView(initialFile)
            };
        }
        else if (ApplicationLifetime is ISingleViewApplicationLifetime singleView)
        {
            singleView.MainView = new ReaderView();
        }

        base.OnFrameworkInitializationCompleted();
    }
}
