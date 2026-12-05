using System.Reflection;
using System.Text.RegularExpressions;
using ComicISO.Format;
using ComicISO.Format.Models;
using SkiaSharp;

namespace ComicISO.Editor;

public sealed record BuiltInComicFont(
    string Id,
    string DisplayName,
    string Category,
    string FileName,
    string License,
    string? LicenseFileName = null);

/// <summary>
/// Manages the built-in open-source comic fonts shipped with ComicISO Editor
/// and handles importing custom .ttf/.otf/.woff2 fonts for embedding into .ciso packages.
/// </summary>
public static partial class ComicFontCatalog
{
    public static IReadOnlyList<BuiltInComicFont> BuiltInFonts { get; } =
    [
        new("comic-neue",          "Comic Neue",          "Dialogue", "ComicNeue-Bold.ttf",          "SIL OFL 1.1", "ComicNeue-OFL.txt"),
        new("bad-comic",           "Bad Comic",           "Dialogue", "BadComic-Regular.ttf",        "SIL OFL 1.1", "BadComic-OFL.txt"),
        new("balsamiq-sans",       "Balsamiq Sans",       "Dialogue", "BalsamiqSans-Regular.ttf",    "SIL OFL 1.1", "BalsamiqSans-OFL.txt"),
        new("patrick-hand",        "Patrick Hand",        "Dialogue", "PatrickHand-Regular.ttf",     "SIL OFL 1.1", "PatrickHand-OFL.txt"),
        new("architects-daughter", "Architects Daughter", "Dialogue", "ArchitectsDaughter-Regular.ttf", "SIL OFL 1.1", "ArchitectsDaughter-OFL.txt"),
        new("kalam",               "Kalam",               "Thought",  "Kalam-Bold.ttf",              "SIL OFL 1.1", "Kalam-OFL.txt"),
        new("boogaloo",            "Boogaloo",            "Cartoon",  "Boogaloo-Regular.ttf",        "SIL OFL 1.1", "Boogaloo-OFL.txt"),
        new("bangers",             "Bangers",             "SFX",      "Bangers-Regular.ttf",         "SIL OFL 1.1", "Bangers-OFL.txt"),
        new("bungee",              "Bungee",              "SFX",      "Bungee-Regular.ttf",          "SIL OFL 1.1", "Bungee-OFL.txt"),
        new("permanent-marker",    "Permanent Marker",    "Shout",    "PermanentMarker-Regular.ttf", "Apache 2.0", "PermanentMarker-LICENSE.txt"),
        new("luckiest-guy",        "Luckiest Guy",        "Title",    "LuckiestGuy-Regular.ttf",     "Apache 2.0", "LuckiestGuy-LICENSE.txt"),
        new("creepster",           "Creepster",           "Horror",   "Creepster-Regular.ttf",       "SIL OFL 1.1", "Creepster-OFL.txt")
    ];

    public static byte[]? LoadBuiltInFontBytes(string builtInFontId)
    {
        var font = BuiltInFonts.FirstOrDefault(f => string.Equals(f.Id, builtInFontId, StringComparison.OrdinalIgnoreCase));
        return font is null ? null : LoadEmbeddedResourceBytes(font.FileName);
    }

    private static byte[]? LoadEmbeddedResourceBytes(string fileName)
    {
        var assembly = Assembly.GetExecutingAssembly();
        var resourceName = assembly.GetManifestResourceNames()
            .FirstOrDefault(n => n.EndsWith("." + fileName, StringComparison.OrdinalIgnoreCase));

        if (resourceName is null)
            return null;

        using var stream = assembly.GetManifestResourceStream(resourceName);
        if (stream is null)
            return null;

        using var ms = new MemoryStream();
        stream.CopyTo(ms);
        return ms.ToArray();
    }

    /// <summary>
    /// Ensures a built-in comic font is embedded inside <paramref name="package"/> (manifest + fonts/ entry).
    /// </summary>
    public static FontEntry EnsureBuiltInFontEmbedded(ComicPackage package, string builtInFontId)
    {
        ArgumentNullException.ThrowIfNull(package);

        var builtIn = BuiltInFonts.FirstOrDefault(f => string.Equals(f.Id, builtInFontId, StringComparison.OrdinalIgnoreCase))
            ?? throw new KeyNotFoundException($"Built-in font '{builtInFontId}' not found.");

        var archivePath = $"fonts/{builtIn.FileName}";
        var existing = package.Manifest.Fonts.FirstOrDefault(
            f => string.Equals(f.Id, builtIn.Id, StringComparison.OrdinalIgnoreCase));

        if (!package.Fonts.ContainsKey(archivePath))
        {
            var bytes = LoadBuiltInFontBytes(builtIn.Id)
                ?? throw new InvalidOperationException($"Embedded font resource '{builtIn.FileName}' could not be loaded.");
            package.Fonts[archivePath] = bytes;
        }

        if (builtIn.LicenseFileName is not null)
        {
            var licenseBytes = LoadEmbeddedResourceBytes(builtIn.LicenseFileName)
                ?? throw new InvalidOperationException($"Embedded font license '{builtIn.LicenseFileName}' could not be loaded.");
            package.Fonts[$"fonts/licenses/{builtIn.LicenseFileName}"] = licenseBytes;
        }

        if (existing is not null)
        {
            existing.File = archivePath;
            return existing;
        }

        var entry = new FontEntry
        {
            Id = builtIn.Id,
            Family = builtIn.DisplayName,
            File = archivePath,
            Fallback = "sans-serif"
        };
        package.Manifest.Fonts.Add(entry);
        return entry;
    }

    /// <summary>
    /// Imports a custom font file (.ttf, .otf, .woff2) and embeds it into <paramref name="package"/>
    /// so it travels inside the .ciso container.
    /// </summary>
    public static FontEntry ImportCustomFont(ComicPackage package, string fileName, byte[] fontBytes)
    {
        ArgumentNullException.ThrowIfNull(package);
        ArgumentException.ThrowIfNullOrWhiteSpace(fileName);
        if (fontBytes is null || fontBytes.Length == 0)
            throw new ArgumentException("Font file is empty.", nameof(fontBytes));

        using var typeface = SKTypeface.FromData(SKData.CreateCopy(fontBytes))
            ?? throw new InvalidDataException($"'{fileName}' is not a valid font file.");

        var familyName = string.IsNullOrWhiteSpace(typeface.FamilyName)
            ? Path.GetFileNameWithoutExtension(fileName)
            : typeface.FamilyName;

        var safeFileName = Path.GetFileName(fileName);
        var archivePath = $"fonts/{safeFileName}";
        var baseId = Slugify(Path.GetFileNameWithoutExtension(safeFileName));
        if (string.IsNullOrWhiteSpace(baseId))
            baseId = "custom-font";

        var uniqueId = baseId;
        var suffix = 2;
        while (package.Manifest.Fonts.Any(f => string.Equals(f.Id, uniqueId, StringComparison.OrdinalIgnoreCase) &&
                                               !string.Equals(f.File, archivePath, StringComparison.OrdinalIgnoreCase)))
        {
            uniqueId = $"{baseId}-{suffix++}";
        }

        package.Fonts[archivePath] = fontBytes;

        var existing = package.Manifest.Fonts.FirstOrDefault(
            f => string.Equals(f.Id, uniqueId, StringComparison.OrdinalIgnoreCase));

        if (existing is not null)
        {
            existing.Family = familyName;
            existing.File = archivePath;
            return existing;
        }

        var entry = new FontEntry
        {
            Id = uniqueId,
            Family = familyName,
            File = archivePath,
            Fallback = "sans-serif"
        };
        package.Manifest.Fonts.Add(entry);
        return entry;
    }

    private static string Slugify(string raw) =>
        NonAlnumRegex().Replace(raw.Trim().ToLowerInvariant(), "-").Trim('-');

    [GeneratedRegex("[^a-z0-9]+")]
    private static partial Regex NonAlnumRegex();
}
