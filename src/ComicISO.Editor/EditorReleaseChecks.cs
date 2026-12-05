using ComicISO.AI;
using ComicISO.Format;
using ComicISO.Format.Models;
using SkiaSharp;

namespace ComicISO.Editor;

internal static class EditorReleaseChecks
{
    public static void Run(ComicPackage package)
    {
        var temporary = Path.Combine(Path.GetTempPath(), "comiciso-aot-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(temporary);
        try
        {
            var settingsPath = Path.Combine(temporary, "translation.json");
            ComicTranslator.SaveSettings(new TranslationSettings { Provider = TranslationProviderKind.DeepL, SourceLanguage = "it", ModelName = "test-model" }, settingsPath);
            if (ComicTranslator.LoadSettings(settingsPath).Provider != TranslationProviderKind.DeepL)
                throw new InvalidDataException("AOT translation settings roundtrip failed.");
            var session = Path.Combine(temporary, "session");
            EditorSessionManager.SaveSession(package, new Dictionary<string, byte[]>(), new EditorSessionState { CurrentLanguage = "it", CurrentPageIndex = 2 }, session);
            if (EditorSessionManager.LoadSession(session).State.CurrentPageIndex != 2)
                throw new InvalidDataException("AOT session roundtrip failed.");
            using var data = SKData.CreateCopy(ComicFontCatalog.LoadBuiltInFontBytes("balsamiq-sans")!);
            using var typeface = SKTypeface.FromData(data);
            using var surface = SKSurface.Create(new SKImageInfo(700, 160));
            surface.Canvas.Clear(SKColors.White);
            using var ink = new SKPaint { Color = SKColors.Black, IsAntialias = true };
            using var font = new SKFont(typeface, 65);
            surface.Canvas.DrawText("HELLO WORLD", 30, 105, SKTextAlign.Left, font, ink);
            using var image = surface.Snapshot(); using var png = image.Encode(SKEncodedImageFormat.Png, 100);
            var text = new TesseractOcrProvider().RecognizeText(png.ToArray(), new RectShape(0, 0, 700, 160), "en");
            if (OperatingSystem.IsWindows() && !text.Contains("HELLO", StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("Native OCR check failed: " + text);
            Console.WriteLine("Editor native settings/session checks passed; OCR result: " + text);
        }
        finally { Directory.Delete(temporary, recursive: true); }
    }
}
