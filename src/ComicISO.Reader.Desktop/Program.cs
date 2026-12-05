using Avalonia;
using ComicISO.Reader.Core;

namespace ComicISO.Reader.Desktop;

internal static class Program
{
    [STAThread]
    public static int Main(string[] args)
    {
        ComicISO.UI.NativeBundle.Initialize();
        if (args is ["--smoke-test"])
            return ComicISO.Demo.ReleaseSmokeTest.Run(_ => ReaderReleaseChecks.Run());
        return BuildAvaloniaApp().StartWithClassicDesktopLifetime(args);
    }

    public static AppBuilder BuildAvaloniaApp()
    {
        var builder = AppBuilder.Configure<App>()
            .UsePlatformDetect()
            .LogToTrace();
        if (ComicISO.UI.NativeBundle.FindLibrary("libAvaloniaNative.dylib") is { } native)
            builder.With(new AvaloniaNativePlatformOptions { AvaloniaNativeLibraryPath = native });
        return builder;
    }
}
