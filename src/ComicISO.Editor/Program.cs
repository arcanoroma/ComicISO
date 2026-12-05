using Avalonia;

namespace ComicISO.Editor;

internal static class Program
{
    [STAThread]
    public static int Main(string[] args)
    {
        if (args is ["--smoke-test"])
            return ComicISO.Demo.ReleaseSmokeTest.Run(package =>
            {
                foreach (var font in ComicFontCatalog.BuiltInFonts)
                    ComicFontCatalog.EnsureBuiltInFontEmbedded(package, font.Id);
            });
        return BuildAvaloniaApp().StartWithClassicDesktopLifetime(args);
    }

    public static AppBuilder BuildAvaloniaApp() =>
        AppBuilder.Configure<App>()
            .UsePlatformDetect()
            .LogToTrace();
}
