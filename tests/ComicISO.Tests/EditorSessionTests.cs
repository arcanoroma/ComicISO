using ComicISO.Editor;
using ComicISO.Format;
using ComicISO.Format.Models;
using SkiaSharp;

namespace ComicISO.Tests;

public class EditorSessionTests
{
    [Fact]
    public void EditorSessionManager_SaveLoadAndClear_PreservesOriginalsAndUiState()
    {
        var tempDir = Path.Combine(Path.GetTempPath(), $"comiciso-session-{Guid.NewGuid():N}");
        try
        {
            Assert.False(EditorSessionManager.HasPendingSession(tempDir));

            using var surface = SKSurface.Create(new SKImageInfo(200, 300));
            surface.Canvas.Clear(SKColors.CornflowerBlue);
            using var img = surface.Snapshot();
            var originalBytes = img.Encode(SKEncodedImageFormat.Webp, 90).ToArray();

            var package = new ComicPackage
            {
                Manifest = new ComicManifest
                {
                    Metadata = new ComicMetadata { Title = "Pending Comic", DefaultLanguage = "it" },
                    Languages = [new LanguageEntry { Code = "it", Name = "Italiano", File = "locales/it.xml" }],
                    Pages = [new PageEntry { Id = "p001", File = "pages/001.webp", Width = 200, Height = 300 }]
                },
                Layout = new ComicLayout
                {
                    Pages = [new PageLayout { PageId = "p001", Regions = [new TextRegion { Id = "p001-r01", Type = RegionType.Thought }] }]
                }
            };
            package.Locales["it"] = new ComicLocale
            {
                Language = "it",
                Entries = [new LocaleEntry { RegionId = "p001-r01", Content = "Sto pensando..." }]
            };
            package.Pages["pages/001.webp"] = originalBytes;

            var originals = new Dictionary<string, byte[]> { ["pages/001.webp"] = originalBytes };
            var state = new EditorSessionState
            {
                CurrentPageIndex = 0,
                CurrentLanguage = "it",
                SelectedRegionId = "p001-r01",
                ZoomSliderValue = 25,
                CleanedRegionIds = ["p001-r01"],
                TypeFontPresets = new Dictionary<string, string> { ["Thought"] = "kalam" }
            };

            EditorSessionManager.SaveSession(package, originals, state, tempDir);
            Assert.True(EditorSessionManager.HasPendingSession(tempDir));

            var loaded = EditorSessionManager.LoadSession(tempDir);
            Assert.Equal("Pending Comic", loaded.Package.Manifest.Metadata.Title);
            Assert.Equal("p001-r01", loaded.State.SelectedRegionId);
            Assert.Equal(25, loaded.State.ZoomSliderValue);
            Assert.Contains("p001-r01", loaded.State.CleanedRegionIds);
            Assert.Equal("kalam", loaded.State.TypeFontPresets["Thought"]);
            Assert.Equal(originalBytes, loaded.OriginalPages["pages/001.webp"]);

            EditorSessionManager.ClearSession(tempDir);
            Assert.False(EditorSessionManager.HasPendingSession(tempDir));
        }
        finally
        {
            if (Directory.Exists(tempDir))
                Directory.Delete(tempDir, recursive: true);
        }
    }
}
