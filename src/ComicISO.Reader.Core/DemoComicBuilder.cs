using ComicISO.Demo;
using ComicISO.Format;
using ComicISO.Format.Models;
using SkiaSharp;

namespace ComicISO.Reader.Core;

/// <summary>
/// Builds the bundled sample comic and a separate multilingual text demonstration.
/// </summary>
public static class DemoComicBuilder
{
    public static MemoryStream BuildDemoStream()
    {
        var stream = new MemoryStream();
        ComicArchiveWriter.Save(SampleComicBuilder.BuildPackage(), stream);
        stream.Position = 0;
        return stream;
    }

    public static MemoryStream BuildTextDemoStream()
    {
        var package = new ComicPackage
        {
            Manifest = new ComicManifest
            {
                Metadata = new ComicMetadata
                {
                    Title = "ComicISO Demo",
                    Series = "Showcase",
                    Issue = "1",
                    Year = 2026,
                    DefaultLanguage = "it",
                    ReadingDirection = ReadingDirection.Ltr,
                    CoverPage = "p001",
                    Authors = [new ComicAuthor { Role = "creator", Name = "ComicISO Project" }]
                },
                Languages =
                [
                    new LanguageEntry { Code = "it", Name = "Italiano", File = "locales/it.xml" },
                    new LanguageEntry { Code = "en", Name = "English", File = "locales/en.xml" },
                    new LanguageEntry { Code = "es", Name = "Español", File = "locales/es.xml" }
                ],
                Pages =
                [
                    new PageEntry { Id = "p001", File = "pages/001.webp", Width = 1000, Height = 1400 },
                    new PageEntry { Id = "p002", File = "pages/002.webp", Width = 1000, Height = 1400 }
                ]
            },
            Layout = new ComicLayout
            {
                Styles =
                [
                    new TextStyle
                    {
                        Id = "dialogue",
                        FontSize = 30,
                        MinFontSize = 14,
                        MaxFontSize = 36,
                        Color = "#141414",
                        Uppercase = true,
                        LineHeight = 1.18
                    },
                    new TextStyle
                    {
                        Id = "caption",
                        FontSize = 26,
                        MinFontSize = 14,
                        MaxFontSize = 30,
                        Color = "#1B1B1B",
                        Italic = true,
                        LineHeight = 1.2
                    },
                    new TextStyle
                    {
                        Id = "sfx",
                        FontSize = 76,
                        Color = "#FF3B1F",
                        StrokeColor = "#FFFFFF",
                        StrokeWidth = 8,
                        Bold = true,
                        Uppercase = true
                    }
                ],
                Pages =
                [
                    new PageLayout
                    {
                        PageId = "p001",
                        Regions =
                        [
                            new TextRegion
                            {
                                Id = "p001-cap",
                                Type = RegionType.Caption,
                                StyleId = "caption",
                                ZIndex = 1,
                                Shape = new RectShape(70, 70, 520, 100),
                                Background = new RegionBackground("#FFF3C4", 1.0),
                                Padding = new RegionPadding(10, 16, 10, 16)
                            },
                            new TextRegion
                            {
                                Id = "p001-b1",
                                Type = RegionType.Speech,
                                StyleId = "dialogue",
                                ZIndex = 2,
                                Shape = new EllipseShape(330, 420, 220, 115),
                                Padding = new RegionPadding(18, 24, 18, 24)
                            },
                            new TextRegion
                            {
                                Id = "p001-b2",
                                Type = RegionType.Speech,
                                StyleId = "dialogue",
                                ZIndex = 3,
                                Shape = new PolygonShape([new(500, 760), new(900, 760), new(920, 960), new(480, 960)]),
                                Padding = new RegionPadding(16, 20, 16, 20)
                            },
                            new TextRegion
                            {
                                Id = "p001-sfx",
                                Type = RegionType.Sfx,
                                StyleId = "sfx",
                                ZIndex = 4,
                                Rotation = -14,
                                AutoFit = false,
                                Shape = new RectShape(100, 1080, 420, 180)
                            }
                        ]
                    },
                    new PageLayout
                    {
                        PageId = "p002",
                        Regions =
                        [
                            new TextRegion
                            {
                                Id = "p002-b1",
                                Type = RegionType.Speech,
                                StyleId = "dialogue",
                                ZIndex = 1,
                                Shape = new EllipseShape(500, 320, 340, 130),
                                Padding = new RegionPadding(20, 30, 20, 30)
                            },
                            new TextRegion
                            {
                                Id = "p002-cap",
                                Type = RegionType.Caption,
                                StyleId = "caption",
                                ZIndex = 2,
                                Shape = new RectShape(180, 1160, 640, 120),
                                Background = new RegionBackground("#E8F4FF", 1.0),
                                Padding = new RegionPadding(12, 18, 12, 18)
                            }
                        ]
                    }
                ]
            }
        };

        package.Locales["it"] = new ComicLocale
        {
            Language = "it",
            Metadata = new LocaleMetadata { Title = "Demo ComicISO" },
            Entries =
            [
                new LocaleEntry { RegionId = "p001-cap", Content = "Un solo file <b>.ciso</b> per tutte le lingue..." },
                new LocaleEntry { RegionId = "p001-b1", Content = "Hai visto? Il testo viene <b>renderizzato</b> al volo!" },
                new LocaleEntry { RegionId = "p001-b2", Content = "Cambia lingua in alto e guarda le bolle adattarsi <i>senza</i> cambiare immagine!" },
                new LocaleEntry { RegionId = "p001-sfx", Content = "ZAP!" },
                new LocaleEntry { RegionId = "p002-b1", Content = "Puoi anche ingrandire i font con lo slider per una lettura più comoda!" },
                new LocaleEntry { RegionId = "p002-cap", Content = "Fine della demo — apri qualsiasi file <b>.ciso</b> dal pulsante in alto." }
            ]
        };

        package.Locales["en"] = new ComicLocale
        {
            Language = "en",
            Metadata = new LocaleMetadata { Title = "ComicISO Demo" },
            Entries =
            [
                new LocaleEntry { RegionId = "p001-cap", Content = "One single <b>.ciso</b> file for every language..." },
                new LocaleEntry { RegionId = "p001-b1", Content = "Did you see that? The text is <b>rendered</b> dynamically!" },
                new LocaleEntry { RegionId = "p001-b2", Content = "Switch the language above and watch the bubbles adapt <i>without</i> swapping artwork!" },
                new LocaleEntry { RegionId = "p001-sfx", Content = "ZAP!" },
                new LocaleEntry { RegionId = "p002-b1", Content = "You can even scale the font size with the slider for accessible reading!" },
                new LocaleEntry { RegionId = "p002-cap", Content = "End of demo — open any <b>.ciso</b> archive from the top toolbar." }
            ]
        };

        package.Locales["es"] = new ComicLocale
        {
            Language = "es",
            Metadata = new LocaleMetadata { Title = "Demo ComicISO" },
            Entries =
            [
                new LocaleEntry { RegionId = "p001-cap", Content = "Un solo archivo <b>.ciso</b> para todos los idiomas..." },
                new LocaleEntry { RegionId = "p001-b1", Content = "¡Lo viste? ¡El texto se <b>renderiza</b> al instante!" },
                new LocaleEntry { RegionId = "p001-b2", Content = "Cambia el idioma arriba y mira cómo se adaptan los globos <i>sin</i> duplicar imágenes!" },
                new LocaleEntry { RegionId = "p001-sfx", Content = "¡ZAS!" },
                new LocaleEntry { RegionId = "p002-b1", Content = "¡También puedes escalar las fuentes con el deslizador para leer mejor!" },
                new LocaleEntry { RegionId = "p002-cap", Content = "Fin de la demo — abre cualquier archivo <b>.ciso</b> desde la barra superior." }
            ]
        };

        package.Pages["pages/001.webp"] = DrawDemoPage1();
        package.Pages["pages/002.webp"] = DrawDemoPage2();

        var ms = new MemoryStream();
        ComicArchiveWriter.Save(package, ms);
        ms.Position = 0;
        return ms;
    }

    private static byte[] DrawDemoPage1()
    {
        using var surface = SKSurface.Create(new SKImageInfo(1000, 1400));
        var c = surface.Canvas;
        c.Clear(new SKColor(246, 246, 248));

        // Panel 1 background
        DrawPanel(c, new SKRect(40, 40, 960, 640), new SKColor(196, 224, 250));
        // Panel 2 background
        DrawPanel(c, new SKRect(40, 680, 960, 1360), new SKColor(250, 226, 198));

        // Clean speech bubble 1 (ellipse)
        DrawBubbleOval(c, new SKRect(110, 305, 550, 535));
        // Clean speech bubble 2 (rounded rect)
        DrawBubbleRect(c, new SKRect(480, 760, 920, 960));

        return EncodeWebp(surface);
    }

    private static byte[] DrawDemoPage2()
    {
        using var surface = SKSurface.Create(new SKImageInfo(1000, 1400));
        var c = surface.Canvas;
        c.Clear(new SKColor(246, 246, 248));

        DrawPanel(c, new SKRect(40, 40, 960, 1360), new SKColor(210, 238, 220));
        DrawBubbleOval(c, new SKRect(160, 190, 840, 450));

        return EncodeWebp(surface);
    }

    private static void DrawPanel(SKCanvas c, SKRect rect, SKColor fill)
    {
        using var fillPaint = new SKPaint { Color = fill, Style = SKPaintStyle.Fill };
        using var borderPaint = new SKPaint { Color = SKColors.Black, Style = SKPaintStyle.Stroke, StrokeWidth = 6 };
        c.DrawRect(rect, fillPaint);
        c.DrawRect(rect, borderPaint);
    }

    private static void DrawBubbleOval(SKCanvas c, SKRect rect)
    {
        using var fill = new SKPaint { Color = SKColors.White, Style = SKPaintStyle.Fill, IsAntialias = true };
        using var stroke = new SKPaint { Color = SKColors.Black, Style = SKPaintStyle.Stroke, StrokeWidth = 4, IsAntialias = true };
        c.DrawOval(rect, fill);
        c.DrawOval(rect, stroke);
    }

    private static void DrawBubbleRect(SKCanvas c, SKRect rect)
    {
        using var fill = new SKPaint { Color = SKColors.White, Style = SKPaintStyle.Fill, IsAntialias = true };
        using var stroke = new SKPaint { Color = SKColors.Black, Style = SKPaintStyle.Stroke, StrokeWidth = 4, IsAntialias = true };
        c.DrawRoundRect(rect, 28, 28, fill);
        c.DrawRoundRect(rect, 28, 28, stroke);
    }

    private static byte[] EncodeWebp(SKSurface surface)
    {
        using var img = surface.Snapshot();
        using var data = img.Encode(SKEncodedImageFormat.Webp, 90);
        return data.ToArray();
    }
}
