using System.Runtime.Versioning;
using Avalonia;
using Avalonia.Browser;
using ComicISO.Reader.Core;

[assembly: SupportedOSPlatform("browser")]

namespace ComicISO.Reader.Browser;

internal static class Program
{
    private static Task Main(string[] args) =>
        BuildAvaloniaApp()
            .StartBrowserAppAsync("out");

    public static AppBuilder BuildAvaloniaApp() =>
        AppBuilder.Configure<App>()
            .LogToTrace();
}
