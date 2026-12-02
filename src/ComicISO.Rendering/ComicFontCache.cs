using ComicISO.Format;
using ComicISO.Format.Models;
using SkiaSharp;

namespace ComicISO.Rendering;

/// <summary>
/// Caches embedded <see cref="SKTypeface"/> instances loaded from a .ciso archive
/// and provides fallback resolution for system fonts and bold/italic styles.
/// </summary>
public sealed class ComicFontCache : IDisposable
{
    private readonly Dictionary<string, SKTypeface> _embeddedById = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, FontEntry> _fontEntries = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<(string Family, bool Bold, bool Italic), SKTypeface> _systemCache = new();
    private bool _disposed;

    public static ComicFontCache FromReader(ComicArchiveReader reader)
    {
        var cache = new ComicFontCache();
        foreach (var font in reader.Manifest.Fonts)
        {
            cache._fontEntries[font.Id] = font;
            var bytes = reader.ReadFontBytes(font.Id);
            if (bytes is { Length: > 0 })
            {
                var typeface = SKTypeface.FromData(SKData.CreateCopy(bytes));
                if (typeface is not null)
                    cache._embeddedById[font.Id] = typeface;
            }
        }
        return cache;
    }

    public static ComicFontCache FromPackage(ComicPackage package)
    {
        var cache = new ComicFontCache();
        foreach (var font in package.Manifest.Fonts)
        {
            cache._fontEntries[font.Id] = font;
            if (!string.IsNullOrWhiteSpace(font.File) &&
                package.Fonts.TryGetValue(font.File, out var bytes) &&
                bytes.Length > 0)
            {
                var typeface = SKTypeface.FromData(SKData.CreateCopy(bytes));
                if (typeface is not null)
                    cache._embeddedById[font.Id] = typeface;
            }
        }
        return cache;
    }

    public SKTypeface Resolve(string? fontId, bool bold = false, bool italic = false)
    {
        if (!string.IsNullOrWhiteSpace(fontId))
        {
            if (fontId.StartsWith("sys:", StringComparison.OrdinalIgnoreCase))
                return ResolveSystem(fontId[4..], "sans-serif", bold, italic);

            if (_embeddedById.TryGetValue(fontId, out var embedded))
                return embedded;

            if (_fontEntries.TryGetValue(fontId, out var entry))
            {
                return ResolveSystem(entry.Family, entry.Fallback, bold, italic);
            }
        }

        return ResolveSystem("sans-serif", null, bold, italic);
    }

    private SKTypeface ResolveSystem(string family, string? fallback, bool bold, bool italic)
    {
        var key = (family, bold, italic);
        if (_systemCache.TryGetValue(key, out var cached))
            return cached;

        var weight = bold ? SKFontStyleWeight.Bold : SKFontStyleWeight.Normal;
        var slant = italic ? SKFontStyleSlant.Italic : SKFontStyleSlant.Upright;
        var style = new SKFontStyle(weight, SKFontStyleWidth.Normal, slant);

        var tf = SKTypeface.FromFamilyName(family, style)
                 ?? (!string.IsNullOrWhiteSpace(fallback) ? SKTypeface.FromFamilyName(fallback, style) : null)
                 ?? SKTypeface.Default;

        _systemCache[key] = tf;
        return tf;
    }

    public void Dispose()
    {
        if (_disposed)
            return;

        _disposed = true;
        foreach (var tf in _embeddedById.Values)
            tf.Dispose();
        _embeddedById.Clear();

        foreach (var tf in _systemCache.Values)
        {
            if (!ReferenceEquals(tf, SKTypeface.Default))
                tf.Dispose();
        }
        _systemCache.Clear();
    }
}
