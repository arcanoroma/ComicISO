using Avalonia;
using Avalonia.iOS;
using ComicISO.Reader.Core;
using Foundation;

namespace ComicISO.Reader.iOS;

[Register("AppDelegate")]
public partial class AppDelegate : AvaloniaAppDelegate<App>
{
    protected override AppBuilder CustomizeAppBuilder(AppBuilder builder) =>
        base.CustomizeAppBuilder(builder)
            .LogToTrace();
}
