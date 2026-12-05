using System.Text;
using ComicISO.Format;
using ComicISO.Format.Models;
using SkiaSharp;

namespace ComicISO.Rendering;

public sealed class RenderOptions
{
    /// <summary>
    /// Draws region outlines (useful in the ComicISO Editor or for layout debugging).
    /// </summary>
    public bool ShowRegionOutlines { get; set; }

    /// <summary>
    /// When true, renders only the page artwork without localized layers.
    /// </summary>
    public bool HideText { get; set; }

    /// <summary>
    /// Optional global font scale multiplier (e.g., for reader accessibility).
    /// </summary>
    public double FontScale { get; set; } = 1.0;

    /// <summary>
    /// Optional forced font family override (e.g., dyslexia-friendly font in Reader).
    /// </summary>
    public string? OverrideFontFamily { get; set; }

    /// <summary>
    /// Optional per-region locale entry resolver (used in Editor mode so individual bubbles
    /// on the same page can be previewed in different languages simultaneously).
    /// </summary>
    public Func<string, LocaleEntry?>? ResolveLocaleEntry { get; set; }

    /// <summary>Optional per-region displayed language for mixed-language Editor previews.</summary>
    public Func<string, string>? ResolveLanguageCode { get; set; }
}

/// <summary>
/// Shared SkiaSharp rendering engine for ComicISO (.ciso) pages.
/// Used identically by both the Editor and the cross-platform Reader.
/// </summary>
public sealed class ComicPageRenderer
{
    public SKBitmap RenderPageToBitmap(
        ComicArchiveReader reader,
        string pageId,
        string languageCode,
        int? targetWidth = null,
        RenderOptions? options = null)
    {
        var pageEntry = reader.Manifest.Pages.FirstOrDefault(
            p => string.Equals(p.Id, pageId, StringComparison.OrdinalIgnoreCase))
            ?? throw new KeyNotFoundException($"Page '{pageId}' not found.");

        using var artworkData = SKData.CreateCopy(reader.ReadPageBytes(pageId));
        using var artwork = SKImage.FromEncodedData(artworkData)
            ?? throw new InvalidDataException($"Could not decode artwork image for page '{pageId}'.");

        var logicalW = pageEntry.Width > 0 ? pageEntry.Width : artwork.Width;
        var logicalH = pageEntry.Height > 0 ? pageEntry.Height : artwork.Height;

        var outW = targetWidth ?? logicalW;
        var outH = (int)Math.Round(outW * ((double)logicalH / logicalW));

        var bitmap = new SKBitmap(outW, outH, SKColorType.Rgba8888, SKAlphaType.Premul);
        using var canvas = new SKCanvas(bitmap);

        var pageLayout = reader.Layout.Pages.FirstOrDefault(
            p => string.Equals(p.PageId, pageId, StringComparison.OrdinalIgnoreCase));

        ComicLocale? locale = null;
        if (!string.IsNullOrWhiteSpace(languageCode))
        {
            try { locale = reader.ReadLocale(languageCode); }
            catch (FileNotFoundException) { /* render clean page if locale missing */ }
        }

        using var fontCache = ComicFontCache.FromReader(reader);
        RenderPage(canvas, new SKSize(outW, outH), artwork, pageEntry, pageLayout, reader.Layout, locale, fontCache, options);
        return bitmap;
    }

    public void RenderPage(
        SKCanvas canvas,
        SKSize viewportSize,
        SKImage artwork,
        PageEntry pageEntry,
        PageLayout? pageLayout,
        ComicLayout comicLayout,
        ComicLocale? locale,
        ComicFontCache fontCache,
        RenderOptions? options = null)
    {
        options ??= new RenderOptions();
        var logicalW = pageEntry.Width > 0 ? (float)pageEntry.Width : artwork.Width;
        var logicalH = pageEntry.Height > 0 ? (float)pageEntry.Height : artwork.Height;

        canvas.Clear(SKColors.Transparent);
        canvas.Save();

        // Map logical page coordinate space to target viewport
        var scaleX = viewportSize.Width / logicalW;
        var scaleY = viewportSize.Height / logicalH;
        canvas.Scale(scaleX, scaleY);

        // 1. Draw clean comic artwork
        var destRect = new SKRect(0, 0, logicalW, logicalH);
        using (var imgPaint = new SKPaint { IsAntialias = true })
        {
            canvas.DrawImage(artwork, destRect, new SKSamplingOptions(SKFilterMode.Linear, SKMipmapMode.Linear), imgPaint);
        }

        if (options.HideText || pageLayout is null || pageLayout.Regions.Count == 0)
        {
            canvas.Restore();
            return;
        }

        var stylesById = comicLayout.Styles.ToDictionary(s => s.Id, StringComparer.OrdinalIgnoreCase);
        var entriesByRegion = locale?.Entries.ToDictionary(e => e.RegionId, StringComparer.OrdinalIgnoreCase)
                              ?? new Dictionary<string, LocaleEntry>(StringComparer.OrdinalIgnoreCase);

        // 2. Render regions sorted by ZIndex
        foreach (var region in pageLayout.Regions.OrderBy(r => r.ZIndex))
        {
            LocaleEntry? localeEntry;
            if (options.ResolveLocaleEntry is not null)
                localeEntry = options.ResolveLocaleEntry(region.Id);
            else
                entriesByRegion.TryGetValue(region.Id, out localeEntry);

            TextStyle? style = null;
            if (!string.IsNullOrWhiteSpace(region.StyleId))
                stylesById.TryGetValue(region.StyleId, out style);

            var displayedLanguage = options.ResolveLanguageCode?.Invoke(region.Id) ?? locale?.Language ?? string.Empty;
            RenderRegion(canvas, region, style ?? new TextStyle(), localeEntry, displayedLanguage, fontCache, options);
        }

        canvas.Restore();
    }

    private static void RenderRegion(
        SKCanvas canvas,
        TextRegion region,
        TextStyle baseStyle,
        LocaleEntry? localeEntry,
        string displayedLanguage,
        ComicFontCache fontCache,
        RenderOptions options)
    {
        var bounds = ShapeGeometry.GetBounds(region.Shape);
        if (bounds.IsEmpty)
            return;

        var rotation = (float)(localeEntry?.Rotation ?? region.Rotation);
        var offsetX = (float)(localeEntry?.OffsetX ?? 0);
        var offsetY = (float)(localeEntry?.OffsetY ?? 0);
        var preservesOriginal = !string.IsNullOrWhiteSpace(region.OriginalLanguage);
        var showLocalizedLayer = !preservesOriginal ||
            (!string.Equals(displayedLanguage, region.OriginalLanguage, StringComparison.OrdinalIgnoreCase) &&
             !string.IsNullOrWhiteSpace(localeEntry?.Content));

        canvas.Save();
        if (!preservesOriginal && (offsetX != 0 || offsetY != 0))
            canvas.Translate(offsetX, offsetY);

        using var shapePath = ShapeGeometry.CreatePath(region.Shape);

        // Optional region background fill (never rotated — stays pinned to the bubble contour)
        if (showLocalizedLayer && region.Background is not null)
        {
            var bgColor = ParseColor(region.Background.Color, SKColors.White);
            var alpha = (byte)Math.Clamp(Math.Round(region.Background.Opacity * 255), 0, 255);
            using var bgPaint = new SKPaint
            {
                Color = bgColor.WithAlpha(alpha),
                Style = SKPaintStyle.Fill,
                IsAntialias = true
            };
            canvas.DrawPath(shapePath, bgPaint);
        }

        // Optional debug / editor outline (never rotated)
        if (options.ShowRegionOutlines)
        {
            using var outlinePaint = new SKPaint
            {
                Color = new SKColor(0, 140, 255, 200),
                Style = SKPaintStyle.Stroke,
                StrokeWidth = 2f,
                IsAntialias = true
            };
            canvas.DrawPath(shapePath, outlinePaint);
        }

        if (showLocalizedLayer && localeEntry is not null && !string.IsNullOrWhiteSpace(localeEntry.Content))
        {
            var fontId = localeEntry.FontId ?? baseStyle.FontId;
            var hasExplicitSize = localeEntry.FontSize is > 0;
            var baseFontSize = (float)((hasExplicitSize ? localeEntry.FontSize!.Value : baseStyle.FontSize) * options.FontScale);
            var padTop = (float)(region.Padding?.Top ?? 0);
            var padBottom = (float)(region.Padding?.Bottom ?? 0);
            var availH = MathF.Max(16f, bounds.Height - padTop - padBottom);

            var minFontSize = hasExplicitSize
                ? MathF.Min(baseFontSize, 8f)
                : (float)((baseStyle.MinFontSize ?? 10.0) * options.FontScale);

            // When AutoFit is ON and no explicit size was typed, allow growing freely up to fill the bubble legibly!
            var maxFontSize = hasExplicitSize
                ? baseFontSize
                : (float)Math.Clamp(
                    Math.Max(baseStyle.MaxFontSize ?? 0, Math.Min(availH * 0.72, Math.Max(baseStyle.FontSize * 3.0, 180.0))),
                    minFontSize,
                    220.0) * (float)options.FontScale;

            var spans = RichTextParser.Parse(localeEntry.Content, baseStyle.Bold, baseStyle.Italic);
            if (baseStyle.Uppercase)
            {
                spans = spans.Select(s => s.IsLineBreak ? s : s with { Text = s.Text.ToUpperInvariant() }).ToList();
            }

            var chosenSize = region.AutoFit
                ? FindBestFontSize(region, baseStyle, spans, fontId, minFontSize, maxFontSize, fontCache, options)
                : baseFontSize;

            var lines = LayoutLines(region, baseStyle, spans, fontId, chosenSize, fontCache, options);

            // Rotate ONLY the text around the bubble center, never the contour
            canvas.Save();
            if (preservesOriginal && (offsetX != 0 || offsetY != 0))
                canvas.Translate(offsetX, offsetY);
            if (MathF.Abs(rotation) > 0.001f)
                canvas.RotateDegrees(rotation, bounds.MidX, bounds.MidY);

            DrawLines(canvas, region, bounds, baseStyle, lines, chosenSize, fontCache, fontId, options);
            canvas.Restore();
        }

        canvas.Restore();
    }

    private sealed record WordToken(string Text, bool Bold, bool Italic, string? ColorHex, bool IsLineBreak);
    private sealed record LaidOutLine(List<WordToken> Tokens, float Width, float LeftLimit, float RightLimit);

    /// <summary>
    /// True grow-and-shrink AutoFit using binary search: finds the LARGEST font size
    /// in [minSize, maxSize] that fits cleanly inside the region's actual geometry (polygon/ellipse/rect).
    /// </summary>
    private static float FindBestFontSize(
        TextRegion region,
        TextStyle style,
        IReadOnlyList<TextSpan> spans,
        string? fontId,
        float minSize,
        float maxSize,
        ComicFontCache fontCache,
        RenderOptions options)
    {
        var bounds = ShapeGeometry.GetBounds(region.Shape);
        var padTop = (float)(region.Padding?.Top ?? 0);
        var padBottom = (float)(region.Padding?.Bottom ?? 0);
        var availHeight = MathF.Max(1f, bounds.Height - padTop - padBottom);

        if (maxSize <= minSize)
            return minSize;

        bool Fits(float candidateSize)
        {
            var lines = LayoutLines(region, style, spans, fontId, candidateSize, fontCache, options);
            var lineAdvance = candidateSize * (float)style.LineHeight;
            var totalHeight = lines.Count * lineAdvance;
            if (totalHeight > availHeight)
                return false;

            // Check each line against its actual vertical position after vertical alignment
            var startY = style.VerticalAlign switch
            {
                VerticalAlignment.Top => bounds.Top + padTop,
                VerticalAlignment.Bottom => bounds.Bottom - padBottom - totalHeight,
                _ => bounds.Top + padTop + MathF.Max(0f, (availHeight - totalHeight) / 2f)
            };

            for (var i = 0; i < lines.Count; i++)
            {
                var lineMidY = Math.Clamp(startY + (i + 0.5f) * lineAdvance, bounds.Top, bounds.Bottom);
                var (left, right) = ShapeGeometry.GetHorizontalSpanAtY(region.Shape, lineMidY, region.Padding);
                var spanW = MathF.Max(1f, right - left);
                if (lines[i].Width > spanW + 1f)
                    return false;
            }

            return true;
        }

        if (!Fits(minSize))
            return minSize;

        var lo = minSize;
        var hi = maxSize;
        for (var iter = 0; iter < 11; iter++)
        {
            var mid = (lo + hi) * 0.5f;
            if (Fits(mid))
                lo = mid;
            else
                hi = mid;
        }

        // Leave a tiny 4% breathing room so lettering never crowds the bubble outline
        return MathF.Max(minSize, lo * 0.96f);
    }

    private static List<LaidOutLine> LayoutLines(
        TextRegion region,
        TextStyle style,
        IReadOnlyList<TextSpan> spans,
        string? fontId,
        float fontSize,
        ComicFontCache fontCache,
        RenderOptions options)
    {
        var bounds = ShapeGeometry.GetBounds(region.Shape);
        var padTop = (float)(region.Padding?.Top ?? 0);
        var lineAdvance = fontSize * (float)style.LineHeight;

        var tokens = Tokenize(spans);
        var lines = new List<LaidOutLine>();
        var currentTokens = new List<WordToken>();
        var currentWidth = 0f;

        (float left, float right) GetLimitsForLine(int lineIndex)
        {
            var sampleY = Math.Clamp(bounds.Top + padTop + (lineIndex + 0.5f) * lineAdvance, bounds.Top, bounds.Bottom);
            return ShapeGeometry.GetHorizontalSpanAtY(region.Shape, sampleY, region.Padding);
        }

        var (leftLimit, rightLimit) = GetLimitsForLine(0);

        foreach (var token in tokens)
        {
            if (token.IsLineBreak)
            {
                lines.Add(new LaidOutLine(currentTokens, currentWidth, leftLimit, rightLimit));
                currentTokens = [];
                currentWidth = 0f;
                (leftLimit, rightLimit) = GetLimitsForLine(lines.Count);
                continue;
            }

            var availWidth = MathF.Max(10f, rightLimit - leftLimit);
            var prefix = currentTokens.Count > 0 ? " " : string.Empty;
            var measured = MeasureText(prefix + token.Text, fontId, fontSize, token.Bold, token.Italic, fontCache, options);

            if (currentTokens.Count > 0 && currentWidth + measured > availWidth)
            {
                lines.Add(new LaidOutLine(currentTokens, currentWidth, leftLimit, rightLimit));
                currentTokens = [token];
                (leftLimit, rightLimit) = GetLimitsForLine(lines.Count);
                currentWidth = MeasureText(token.Text, fontId, fontSize, token.Bold, token.Italic, fontCache, options);
            }
            else
            {
                currentTokens.Add(token);
                currentWidth += measured;
            }
        }

        if (currentTokens.Count > 0 || lines.Count == 0)
            lines.Add(new LaidOutLine(currentTokens, currentWidth, leftLimit, rightLimit));

        return lines;
    }

    private static void DrawLines(
        SKCanvas canvas,
        TextRegion region,
        SKRect bounds,
        TextStyle style,
        List<LaidOutLine> lines,
        float fontSize,
        ComicFontCache fontCache,
        string? fontId,
        RenderOptions options)
    {
        var padTop = (float)(region.Padding?.Top ?? 0);
        var padBottom = (float)(region.Padding?.Bottom ?? 0);
        var lineAdvance = fontSize * (float)style.LineHeight;
        var totalHeight = lines.Count * lineAdvance;

        var startY = style.VerticalAlign switch
        {
            VerticalAlignment.Top => bounds.Top + padTop,
            VerticalAlignment.Bottom => bounds.Bottom - padBottom - totalHeight,
            _ => bounds.Top + padTop + MathF.Max(0f, (bounds.Height - padTop - padBottom - totalHeight) / 2f)
        };

        var defaultColor = ParseColor(style.Color, SKColors.Black);
        if (!string.IsNullOrWhiteSpace(region.OriginalLanguage) && region.Background is not null)
        {
            var background = ParseColor(region.Background.Color, SKColors.White);
            if (0.299 * background.Red + 0.587 * background.Green + 0.114 * background.Blue < 128)
                defaultColor = SKColors.White;
        }
        var hasStroke = !string.IsNullOrWhiteSpace(style.StrokeColor) && (style.StrokeWidth ?? 0) > 0;
        var strokeColor = hasStroke ? ParseColor(style.StrokeColor!, SKColors.White) : SKColors.Transparent;
        var strokeWidth = (float)(style.StrokeWidth ?? 0);

        for (var i = 0; i < lines.Count; i++)
        {
            var line = lines[i];
            if (line.Tokens.Count == 0)
                continue;

            var baselineY = startY + (i + 0.82f) * lineAdvance;
            var (leftLimit, rightLimit) = ShapeGeometry.GetHorizontalSpanAtY(region.Shape, baselineY - fontSize * 0.3f, region.Padding);
            var spanWidth = MathF.Max(1f, rightLimit - leftLimit);

            var cursorX = style.Align switch
            {
                TextAlignment.Left => leftLimit,
                TextAlignment.Right => rightLimit - line.Width,
                _ => leftLimit + (spanWidth - line.Width) / 2f
            };

            for (var t = 0; t < line.Tokens.Count; t++)
            {
                var token = line.Tokens[t];
                var text = t > 0 ? " " + token.Text : token.Text;

                var typeface = ResolveTypefaceForText(text, fontId, token.Bold, token.Italic, fontCache, options);
                using var skFont = new SKFont(typeface, fontSize) { Subpixel = true, Edging = SKFontEdging.Antialias };

                if (hasStroke)
                {
                    using var strokePaint = new SKPaint
                    {
                        Color = strokeColor,
                        Style = SKPaintStyle.Stroke,
                        StrokeWidth = strokeWidth,
                        StrokeJoin = SKStrokeJoin.Round,
                        IsAntialias = true
                    };
                    canvas.DrawText(text, cursorX, baselineY, SKTextAlign.Left, skFont, strokePaint);
                }

                var fillColor = !string.IsNullOrWhiteSpace(token.ColorHex)
                    ? ParseColor(token.ColorHex, defaultColor)
                    : defaultColor;

                using var fillPaint = new SKPaint
                {
                    Color = fillColor,
                    Style = SKPaintStyle.Fill,
                    IsAntialias = true
                };
                canvas.DrawText(text, cursorX, baselineY, SKTextAlign.Left, skFont, fillPaint);

                cursorX += skFont.MeasureText(text);
            }
        }
    }

    private static List<WordToken> Tokenize(IReadOnlyList<TextSpan> spans)
    {
        var tokens = new List<WordToken>();
        foreach (var span in spans)
        {
            if (span.IsLineBreak)
            {
                tokens.Add(new WordToken(string.Empty, span.Bold, span.Italic, span.ColorHex, IsLineBreak: true));
                continue;
            }

            var words = span.Text.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            foreach (var word in words)
            {
                tokens.Add(new WordToken(word, span.Bold, span.Italic, span.ColorHex, IsLineBreak: false));
            }
        }
        return tokens;
    }

    private static float MeasureText(
        string text,
        string? fontId,
        float fontSize,
        bool bold,
        bool italic,
        ComicFontCache fontCache,
        RenderOptions options)
    {
        var typeface = ResolveTypefaceForText(text, fontId, bold, italic, fontCache, options);
        using var skFont = new SKFont(typeface, fontSize) { Subpixel = true };
        return skFont.MeasureText(text);
    }

    private static SKTypeface ResolveTypefaceForText(
        string text,
        string? fontId,
        bool bold,
        bool italic,
        ComicFontCache fontCache,
        RenderOptions options)
    {
        var primary = ResolveTypeface(fontId, bold, italic, fontCache, options);
        if (string.IsNullOrWhiteSpace(text))
            return primary;

        // If the selected comic font is missing glyphs (e.g. Japanese/CJK/Arabic/Cyrillic in a Latin comic font),
        // automatically fall back to a system typeface that actually supports those characters!
        using var checkFont = new SKFont(primary, 24);
        if (checkFont.ContainsGlyphs(text))
            return primary;

        var weight = bold ? SKFontStyleWeight.Bold : SKFontStyleWeight.Normal;
        var slant = italic ? SKFontStyleSlant.Italic : SKFontStyleSlant.Upright;
        var style = new SKFontStyle(weight, SKFontStyleWidth.Normal, slant);

        foreach (var rune in text.EnumerateRunes())
        {
            if (Rune.IsWhiteSpace(rune))
                continue;
            if (checkFont.GetGlyph(rune.Value) == 0)
            {
                var matched = SKFontManager.Default.MatchCharacter(null, style, null, rune.Value);
                if (matched is not null)
                    return matched;
            }
        }

        return primary;
    }

    private static SKTypeface ResolveTypeface(
        string? fontId,
        bool bold,
        bool italic,
        ComicFontCache fontCache,
        RenderOptions options)
    {
        if (!string.IsNullOrWhiteSpace(options.OverrideFontFamily))
        {
            var weight = bold ? SKFontStyleWeight.Bold : SKFontStyleWeight.Normal;
            var slant = italic ? SKFontStyleSlant.Italic : SKFontStyleSlant.Upright;
            return SKTypeface.FromFamilyName(options.OverrideFontFamily, new SKFontStyle(weight, SKFontStyleWidth.Normal, slant))
                   ?? fontCache.Resolve(fontId, bold, italic);
        }

        return fontCache.Resolve(fontId, bold, italic);
    }

    private static SKColor ParseColor(string hex, SKColor fallback) =>
        SKColor.TryParse(hex, out var parsed) ? parsed : fallback;
}
