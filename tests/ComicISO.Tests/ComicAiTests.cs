using ComicISO.AI;
using ComicISO.Format;
using ComicISO.Format.Models;
using SkiaSharp;

namespace ComicISO.Tests;

public class ComicAiTests
{
    [Fact]
    public void HeuristicBubbleDetector_FindsEnclosedWhiteSpeechBubble()
    {
        var pageBytes = DrawPageWithSpeechBubble();

        var detector = new HeuristicBubbleDetector();
        var bubbles = detector.DetectBubbles(pageBytes);

        Assert.NotEmpty(bubbles);
        Assert.Contains(bubbles, b => b.Confidence > 0f);
    }

    [Fact]
    public void ComicAnalysisPipeline_DetectsAndCleansBubblesOnPage()
    {
        var pageBytes = DrawPageWithSpeechBubble();

        var package = new ComicPackage
        {
            Manifest = new ComicManifest
            {
                Metadata = new ComicMetadata { Title = "AI Test", DefaultLanguage = "it" },
                Languages = [new LanguageEntry { Code = "it", Name = "Italiano", File = "locales/it.xml" }],
                Pages = [new PageEntry { Id = "p001", File = "pages/001.webp", Width = 800, Height = 1200 }]
            },
            Layout = new ComicLayout
            {
                Styles = [new TextStyle { Id = "dialogue", FontSize = 32 }],
                Pages = [new PageLayout { PageId = "p001" }]
            }
        };
        package.Locales["it"] = new ComicLocale { Language = "it" };
        package.Pages["pages/001.webp"] = pageBytes;

        var pipeline = new ComicAnalysisPipeline();
        var result = pipeline.AnalyzePage(package, "p001", new ComicAnalysisOptions
        {
            TargetLanguage = "it",
            CleanArtwork = true,
            RunOcr = false
        });

        Assert.True(result.RegionsDetected >= 1);
        Assert.Equal(result.RegionsDetected, result.RegionsCleaned);
        Assert.NotEmpty(package.Layout.Pages[0].Regions);
    }

    [Fact]
    public void HeuristicBubbleDetector_DetectsColoredRectangularCaptionWithText_AndIgnoresEmptyBox()
    {
        using var surface = SKSurface.Create(new SKImageInfo(800, 1000));
        var c = surface.Canvas;
        c.Clear(new SKColor(60, 80, 110));

        // 1. Cream rectangular caption WITH text inside
        using var cream = new SKPaint { Color = new SKColor(250, 240, 195), Style = SKPaintStyle.Fill };
        using var border = new SKPaint { Color = SKColors.Black, Style = SKPaintStyle.Stroke, StrokeWidth = 4 };
        var captionRect = new SKRect(80, 80, 560, 230);
        c.DrawRect(captionRect, cream);
        c.DrawRect(captionRect, border);

        using var font = new SKFont(SKTypeface.Default, 36);
        using var ink = new SKPaint { Color = SKColors.Black, IsAntialias = true };
        c.DrawText("CIAO MONDO!", 130, 170, SKTextAlign.Left, font, ink);
        // A fixed, solid letter stroke keeps the point prompt independent of
        // platform font metrics and antialiasing along the rendered text edges.
        using var solidInk = new SKPaint { Color = SKColors.Black, IsAntialias = false };
        c.DrawRect(new SKRect(490, 145, 496, 165), solidInk);

        // 2. Empty uniform light box WITHOUT any text inside (should be rejected)
        var emptyRect = new SKRect(80, 600, 420, 760);
        c.DrawRect(emptyRect, cream);
        c.DrawRect(emptyRect, border);

        using var img = surface.Snapshot();
        var bytes = img.Encode(SKEncodedImageFormat.Webp, 95).ToArray();

        var detector = new HeuristicBubbleDetector();
        var bubbles = detector.DetectBubbles(bytes);

        var detected = Assert.Single(bubbles);
        Assert.IsType<RectShape>(detected.Shape);

        // Also verify Tesseract OCR reads the text when native library is available
        var ocr = new TesseractOcrProvider();
        var text = ocr.RecognizeText(bytes, detected.Shape, "it");
        if (!string.IsNullOrEmpty(text))
            Assert.Contains("CIAO", text, StringComparison.OrdinalIgnoreCase);

        // Also verify SmartBubbleSegmenter traces the caption even when clicking directly on the black text!
        var segmenter = new SmartBubbleSegmenter();
        var clicked = segmenter.SegmentAtPoint(bytes, new Point2D(492, 155));
        Assert.NotNull(clicked);
        Assert.IsType<RectShape>(clicked.Shape);
    }

    [Fact]
    public async Task ComicTranslator_TranslatesRegionsToTargetLocalePreservingSource()
    {
        var package = new ComicPackage();
        package.Locales["it"] = new ComicLocale
        {
            Language = "it",
            Entries = [new LocaleEntry { RegionId = "p001-r01", Content = "Attento <b>amico</b>!" }]
        };

        var fakeProvider = new FakeTranslator();
        var count = await ComicTranslator.TranslateRegionsAsync(
            package,
            ["p001-r01"],
            "it",
            "en",
            fakeProvider);

        Assert.Equal(1, count);
        Assert.Equal("Attento <b>amico</b>!", package.Locales["it"].Entries[0].Content);
        Assert.Equal("[en] Attento <b>amico</b>!", package.Locales["en"].Entries[0].Content);
    }

    private sealed class FakeTranslator : ITranslationProvider
    {
        public Task<string> TranslateAsync(string text, string sourceLang, string targetLang, CancellationToken cancellationToken = default) =>
            Task.FromResult($"[{targetLang}] {text}");
    }

    private static byte[] DrawPageWithSpeechBubble()
    {
        using var surface = SKSurface.Create(new SKImageInfo(800, 1200));
        var c = surface.Canvas;
        c.Clear(new SKColor(70, 95, 130)); // Dark panel background

        using var white = new SKPaint { Color = SKColors.White, Style = SKPaintStyle.Fill, IsAntialias = true };
        using var border = new SKPaint { Color = SKColors.Black, Style = SKPaintStyle.Stroke, StrokeWidth = 5, IsAntialias = true };
        var bubbleRect = new SKRect(150, 180, 650, 440);
        c.DrawOval(bubbleRect, white);
        c.DrawOval(bubbleRect, border);

        // Simulated black lettering inside bubble
        using var textPaint = new SKPaint { Color = SKColors.Black, Style = SKPaintStyle.Fill };
        c.DrawRect(new SKRect(280, 290, 520, 330), textPaint);

        using var img = surface.Snapshot();
        return img.Encode(SKEncodedImageFormat.Webp, 90).ToArray();
    }
}
