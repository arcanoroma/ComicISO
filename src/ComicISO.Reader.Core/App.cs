using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Styling;
using Avalonia.Themes.Fluent;
using ComicISO.UI;

namespace ComicISO.Reader.Core;

public sealed class App : Application
{
    public override void Initialize()
    {
        StudioTheme.Install(this);
    }

    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            var initialFile = desktop.Args is { Length: > 0 } ? desktop.Args[0] : null;
            var window = new Window
            {
                Title = "ComicISO Reader",
                Width = 1160,
                Height = 900,
                MinWidth = 780,
                MinHeight = 620
            };
            window.Content = StudioChrome.Wrap(window, new ReaderView(initialFile), "Reader");
            desktop.MainWindow = window;
        }
        else if (ApplicationLifetime is ISingleViewApplicationLifetime singleView)
        {
            singleView.MainView = new ReaderView();
        }

        base.OnFrameworkInitializationCompleted();
    }
}
