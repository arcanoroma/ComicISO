using System.Text.Json;
using ComicISO.Format;
using ComicISO.Format.Models;

namespace ComicISO.Editor;

public sealed class EditorSessionState
{
    public string Title { get; set; } = string.Empty;
    public int CurrentPageIndex { get; set; }
    public string CurrentLanguage { get; set; } = "it";
    public string? SelectedRegionId { get; set; }
    public double ZoomSliderValue { get; set; }
    public List<string> CleanedRegionIds { get; set; } = [];
    public Dictionary<string, string> TypeFontPresets { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    public Dictionary<string, Dictionary<string, string>> LanguageFontPresets { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    public DateTime SavedAtUtc { get; set; } = DateTime.UtcNow;
}

public sealed record LoadedSession(
    ComicPackage Package,
    Dictionary<string, byte[]> OriginalPages,
    EditorSessionState State);

/// <summary>
/// Persists and restores pending Editor work (including untouched original pages for
/// non-destructive contour deletion, cleaned pages, translations, active page, zoom, and font presets).
/// </summary>
public static class EditorSessionManager
{
    private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = true };

    public static string DefaultSessionDirectory => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "ComicISO",
        "PendingSession");

    public static Dictionary<RegionType, string> CreateDefaultTypeFontPresets() => new()
    {
        [RegionType.Speech] = "comic-neue",
        [RegionType.Thought] = "kalam",
        [RegionType.Shout] = "permanent-marker",
        [RegionType.Caption] = "patrick-hand",
        [RegionType.Sfx] = "bangers"
    };

    public static bool HasPendingSession(string? sessionDir = null)
    {
        var dir = sessionDir ?? DefaultSessionDirectory;
        return File.Exists(Path.Combine(dir, "project.ciso")) &&
               File.Exists(Path.Combine(dir, "session.json"));
    }

    public static EditorSessionState? PeekPendingSessionState(string? sessionDir = null)
    {
        var dir = sessionDir ?? DefaultSessionDirectory;
        var statePath = Path.Combine(dir, "session.json");
        if (!File.Exists(statePath))
            return null;

        try
        {
            var json = File.ReadAllText(statePath);
            return JsonSerializer.Deserialize<EditorSessionState>(json, JsonOptions);
        }
        catch
        {
            return null;
        }
    }

    public static void SaveSession(
        ComicPackage package,
        IReadOnlyDictionary<string, byte[]> originalPages,
        EditorSessionState state,
        string? sessionDir = null)
    {
        var dir = sessionDir ?? DefaultSessionDirectory;
        Directory.CreateDirectory(dir);

        var cisoPath = Path.Combine(dir, "project.ciso");
        ComicArchiveWriter.Save(package, cisoPath);

        var origDir = Path.Combine(dir, "originals");
        if (Directory.Exists(origDir))
            Directory.Delete(origDir, recursive: true);
        Directory.CreateDirectory(origDir);

        foreach (var (archivePath, bytes) in originalPages)
        {
            var fileName = Path.GetFileName(archivePath);
            if (!string.IsNullOrWhiteSpace(fileName))
                File.WriteAllBytes(Path.Combine(origDir, fileName), bytes);
        }

        state.Title = package.Manifest.Metadata.Title;
        state.SavedAtUtc = DateTime.UtcNow;
        File.WriteAllText(Path.Combine(dir, "session.json"), JsonSerializer.Serialize(state, JsonOptions));
    }

    public static LoadedSession LoadSession(string? sessionDir = null)
    {
        var dir = sessionDir ?? DefaultSessionDirectory;
        var cisoPath = Path.Combine(dir, "project.ciso");
        var statePath = Path.Combine(dir, "session.json");

        ComicPackage package;
        using (var reader = ComicArchiveReader.Open(cisoPath))
            package = reader.ToPackage();

        var state = JsonSerializer.Deserialize<EditorSessionState>(File.ReadAllText(statePath), JsonOptions)
                    ?? new EditorSessionState();

        var originals = new Dictionary<string, byte[]>(StringComparer.OrdinalIgnoreCase);
        var origDir = Path.Combine(dir, "originals");
        foreach (var page in package.Manifest.Pages)
        {
            var fileName = Path.GetFileName(page.File);
            var origFile = Path.Combine(origDir, fileName);
            if (File.Exists(origFile))
                originals[page.File] = File.ReadAllBytes(origFile);
            else if (package.Pages.TryGetValue(page.File, out var fallback))
                originals[page.File] = fallback;
        }

        return new LoadedSession(package, originals, state);
    }

    public static void ClearSession(string? sessionDir = null)
    {
        var dir = sessionDir ?? DefaultSessionDirectory;
        if (Directory.Exists(dir))
            Directory.Delete(dir, recursive: true);
    }
}
