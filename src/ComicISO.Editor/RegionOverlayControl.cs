using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Threading;
using ComicISO.Format.Models;

namespace ComicISO.Editor;

/// <summary>
/// Control point for the manual Pen Tool (sharp corner when handles equal Position,
/// smooth cubic Bézier curve when dragged).
/// </summary>
public sealed class PenAnchor
{
    public Point2D Position { get; set; }
    public Point2D HandleIn { get; set; }
    public Point2D HandleOut { get; set; }

    public PenAnchor(Point2D pos)
    {
        Position = pos;
        HandleIn = pos;
        HandleOut = pos;
    }

    public bool HasHandles => HandleIn != Position || HandleOut != Position;
}

/// <summary>
/// Lightweight transparent overlay rendered on top of the comic page canvas that draws:
/// - Animated "marching ants" dashed outlines for all regions
/// - Clickable red "✕" delete button at top-right of the selected contour
/// - Clickable per-language status tags ([IT] [EN] [ES]) directly below every contour
/// - Live cubic Bézier / polygon Pen Tool preview
/// </summary>
public sealed class RegionOverlayControl : Control
{
    private sealed record LanguageTagHitbox(Rect Bounds, TextRegion Region, string LanguageCode);

    private readonly DispatcherTimer _timer;
    private readonly List<LanguageTagHitbox> _languageTagHitboxes = [];
    private double _dashOffset;
    private Point? _deleteButtonCenter;
    private const double DeleteButtonRadius = 11.0;

    public IReadOnlyList<TextRegion> Regions { get; set; } = [];
    public TextRegion? SelectedRegion { get; set; }
    public IReadOnlyList<string> LanguageCodes { get; set; } = [];

    /// <summary>
    /// Returns true if the given (regionId, langCode) already contains text.
    /// </summary>
    public Func<string, string, bool>? HasTextForLanguage { get; set; }

    /// <summary>
    /// Returns the language code currently displayed on the given regionId.
    /// </summary>
    public Func<string, string>? GetDisplayedLanguage { get; set; }

    public IReadOnlyList<PenAnchor> PenAnchors { get; set; } = [];
    public Point2D? PenHoverPoint { get; set; }
    public bool PenHoverClosesPath { get; set; }
    public Point? PointerPosition { get; set; }
    public double PageWidth { get; set; } = 1;
    public double PageHeight { get; set; } = 1;
    public bool ShowOutlines { get; set; } = true;

    public RegionOverlayControl()
    {
        IsHitTestVisible = false;
        _timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(33) };
        _timer.Tick += (_, _) =>
        {
            var hasOutlines = ShowOutlines && (Regions.Count > 0 || PenAnchors.Count > 0);
            if (!hasOutlines)
                return;

            if (hasOutlines)
                _dashOffset = (_dashOffset + 0.9) % 24.0;

            InvalidateVisual();
        };
        _timer.Start();
    }

    public bool HitTestDeleteButton(Point controlPos)
    {
        if (!ShowOutlines || SelectedRegion is null || _deleteButtonCenter is null)
            return false;

        var dx = controlPos.X - _deleteButtonCenter.Value.X;
        var dy = controlPos.Y - _deleteButtonCenter.Value.Y;
        return (dx * dx + dy * dy) <= (DeleteButtonRadius + 4) * (DeleteButtonRadius + 4);
    }

    public bool HitTestLanguageTag(Point controlPos, out TextRegion? region, out string languageCode)
    {
        region = null;
        languageCode = string.Empty;
        if (!ShowOutlines)
            return false;

        // Check in reverse draw order so topmost tags win
        for (var i = _languageTagHitboxes.Count - 1; i >= 0; i--)
        {
            var box = _languageTagHitboxes[i];
            if (box.Bounds.Inflate(2).Contains(controlPos))
            {
                region = box.Region;
                languageCode = box.LanguageCode;
                return true;
            }
        }
        return false;
    }

    public override void Render(DrawingContext context)
    {
        base.Render(context);
        _deleteButtonCenter = null;
        _languageTagHitboxes.Clear();

        if (!ShowOutlines || PageWidth <= 0 || PageHeight <= 0 || Bounds.Width <= 0 || Bounds.Height <= 0)
        {
            return;
        }

        var scaleX = Bounds.Width / PageWidth;
        var scaleY = Bounds.Height / PageHeight;

        var darkBacking = new Pen(new SolidColorBrush(Color.FromArgb(190, 0, 0, 0)), 2.4);
        var normalAnts = new Pen(
            new SolidColorBrush(Color.FromArgb(240, 0, 210, 255)),
            2.0,
            new DashStyle([6, 6], _dashOffset));
        var selectedAnts = new Pen(
            new SolidColorBrush(Color.FromArgb(255, 255, 200, 0)),
            2.8,
            new DashStyle([7, 5], -_dashOffset * 1.4));

        foreach (var region in Regions)
        {
            var isSelected = ReferenceEquals(region, SelectedRegion);
            DrawShape(context, region, scaleX, scaleY, darkBacking, isSelected ? selectedAnts : normalAnts, isSelected);
        }

        if (PenAnchors.Count > 0)
        {
            DrawPenPreview(context, scaleX, scaleY);
        }

    }

    private void DrawShape(
        DrawingContext context,
        TextRegion region,
        double scaleX,
        double scaleY,
        Pen backingPen,
        Pen antsPen,
        bool isSelected)
    {
        var geometry = BuildGeometry(region.Shape, scaleX, scaleY, out _, out var topRight, out var bottomLeft);
        if (geometry is null)
            return;

        context.DrawGeometry(null, backingPen, geometry);
        context.DrawGeometry(null, antsPen, geometry);

        if (isSelected)
            DrawDeleteButton(context, topRight);

        if (LanguageCodes.Count > 0)
            DrawLanguageTags(context, region, bottomLeft);
    }

    private void DrawLanguageTags(DrawingContext context, TextRegion region, Point bottomLeft)
    {
        var activeLang = GetDisplayedLanguage?.Invoke(region.Id) ?? string.Empty;
        var cursorX = Math.Max(2.0, bottomLeft.X);
        var tagY = Math.Min(Math.Max(2.0, bottomLeft.Y + 4.0), Math.Max(2.0, Bounds.Height - 22.0));

        var filledBg = new SolidColorBrush(Color.FromArgb(235, 31, 138, 84));        // Solid green = translated / has text
        var filledActiveBg = new SolidColorBrush(Color.FromArgb(245, 45, 108, 223)); // Solid blue = active displayed & has text
        var emptyBg = new SolidColorBrush(Color.FromArgb(190, 22, 25, 34));          // Dark hollow = empty (click to translate!)
        var emptyPen = new Pen(new SolidColorBrush(Color.FromArgb(190, 150, 160, 180)), 1.2);
        var activeBorderPen = new Pen(Brushes.White, 1.6);

        foreach (var langCode in LanguageCodes)
        {
            var hasText = HasTextForLanguage?.Invoke(region.Id, langCode) == true;
            var isDisplayed = string.Equals(activeLang, langCode, StringComparison.OrdinalIgnoreCase);

            var labelText = langCode.ToUpperInvariant();
            IBrush fg = hasText || isDisplayed
                ? Brushes.White
                : new SolidColorBrush(Color.FromRgb(165, 175, 195));

            var formatted = new FormattedText(
                labelText,
                CultureInfo.InvariantCulture,
                FlowDirection.LeftToRight,
                new Typeface(FontFamily.Default, FontStyle.Normal, FontWeight.Bold),
                10,
                fg);

            const double padX = 8;
            const double padY = 3;
            var w = Math.Max(30, formatted.Width + padX * 2);
            var h = Math.Max(22, formatted.Height + padY * 2);
            var rect = new Rect(cursorX, tagY, w, h);

            IBrush bg = hasText
                ? (isDisplayed ? filledActiveBg : filledBg)
                : emptyBg;

            Pen? border = isDisplayed
                ? activeBorderPen
                : (hasText ? null : emptyPen);

            context.DrawRectangle(bg, border, rect, h / 2, h / 2);
            var textX = rect.X + (w - formatted.Width) / 2.0;
            context.DrawText(formatted, new Point(textX, rect.Y + (h - formatted.Height) / 2.0));

            _languageTagHitboxes.Add(new LanguageTagHitbox(rect, region, langCode));
            cursorX += w + 4.0;
        }
    }

    private void DrawDeleteButton(DrawingContext context, Point topRight)
    {
        var cx = Math.Clamp(topRight.X + 4, DeleteButtonRadius + 2, Math.Max(DeleteButtonRadius + 2, Bounds.Width - DeleteButtonRadius - 2));
        var cy = Math.Clamp(topRight.Y - 4, DeleteButtonRadius + 2, Math.Max(DeleteButtonRadius + 2, Bounds.Height - DeleteButtonRadius - 2));
        var center = new Point(cx, cy);
        _deleteButtonCenter = center;

        var redFill = new SolidColorBrush(Color.FromRgb(225, 42, 42));
        var whiteBorder = new Pen(Brushes.White, 1.8);
        context.DrawEllipse(redFill, whiteBorder, center, DeleteButtonRadius, DeleteButtonRadius);

        var xPen = new Pen(Brushes.White, 2.2, lineCap: PenLineCap.Round);
        const double arm = 4.2;
        context.DrawLine(xPen, new Point(cx - arm, cy - arm), new Point(cx + arm, cy + arm));
        context.DrawLine(xPen, new Point(cx + arm, cy - arm), new Point(cx - arm, cy + arm));
    }

    private void DrawPenPreview(DrawingContext context, double sx, double sy)
    {
        var curvePen = new Pen(new SolidColorBrush(Color.FromRgb(80, 255, 140)), 2.4);
        var rubberPen = new Pen(new SolidColorBrush(Color.FromArgb(180, 80, 255, 140)), 1.6, new DashStyle([4, 4], 0));
        var handlePen = new Pen(new SolidColorBrush(Color.FromArgb(200, 255, 220, 90)), 1.3);

        var geo = new StreamGeometry();
        using (var ctx = geo.Open())
        {
            ctx.BeginFigure(ToControl(PenAnchors[0].Position, sx, sy), isFilled: false);
            for (var i = 1; i < PenAnchors.Count; i++)
            {
                var prev = PenAnchors[i - 1];
                var curr = PenAnchors[i];
                ctx.CubicBezierTo(
                    ToControl(prev.HandleOut, sx, sy),
                    ToControl(curr.HandleIn, sx, sy),
                    ToControl(curr.Position, sx, sy));
            }
            ctx.EndFigure(isClosed: false);
        }
        context.DrawGeometry(null, curvePen, geo);

        if (PenHoverPoint.HasValue)
        {
            var last = PenAnchors[^1];
            var target = PenHoverClosesPath ? PenAnchors[0].Position : PenHoverPoint.Value;
            context.DrawLine(rubberPen, ToControl(last.Position, sx, sy), ToControl(target, sx, sy));
        }

        for (var i = 0; i < PenAnchors.Count; i++)
        {
            var a = PenAnchors[i];
            var p = ToControl(a.Position, sx, sy);

            if (a.HasHandles)
            {
                var hIn = ToControl(a.HandleIn, sx, sy);
                var hOut = ToControl(a.HandleOut, sx, sy);
                context.DrawLine(handlePen, hIn, hOut);
                context.DrawEllipse(Brushes.Yellow, null, hIn, 3.2, 3.2);
                context.DrawEllipse(Brushes.Yellow, null, hOut, 3.2, 3.2);
            }

            var isFirstAndClosable = i == 0 && PenHoverClosesPath;
            var fill = isFirstAndClosable ? Brushes.LimeGreen : Brushes.White;
            var stroke = new Pen(isFirstAndClosable ? Brushes.White : Brushes.Black, 1.5);
            context.DrawEllipse(fill, stroke, p, isFirstAndClosable ? 6.0 : 4.2, isFirstAndClosable ? 6.0 : 4.2);
        }
    }

    public static PolygonShape SamplePenPathToPolygon(IReadOnlyList<PenAnchor> anchors, int samplesPerCurve = 12)
    {
        var points = new List<Point2D>();
        var count = anchors.Count;
        for (var i = 0; i < count; i++)
        {
            var a = anchors[i];
            var b = anchors[(i + 1) % count];
            points.Add(a.Position);

            var isCurved = a.HandleOut != a.Position || b.HandleIn != b.Position;
            if (!isCurved)
                continue;

            for (var s = 1; s < samplesPerCurve; s++)
            {
                var t = (double)s / samplesPerCurve;
                var u = 1.0 - t;
                var x = u * u * u * a.Position.X
                        + 3 * u * u * t * a.HandleOut.X
                        + 3 * u * t * t * b.HandleIn.X
                        + t * t * t * b.Position.X;
                var y = u * u * u * a.Position.Y
                        + 3 * u * u * t * a.HandleOut.Y
                        + 3 * u * t * t * b.HandleIn.Y
                        + t * t * t * b.Position.Y;
                points.Add(new Point2D(x, y));
            }
        }

        return new PolygonShape(points);
    }

    private static Point ToControl(Point2D pt, double sx, double sy) => new(pt.X * sx, pt.Y * sy);

    private static Geometry? BuildGeometry(
        RegionShape shape,
        double sx,
        double sy,
        out Point topLeft,
        out Point topRight,
        out Point bottomLeft)
    {
        switch (shape)
        {
            case RectShape r:
            {
                var rect = new Rect(r.X * sx, r.Y * sy, r.Width * sx, r.Height * sy);
                topLeft = rect.TopLeft;
                topRight = rect.TopRight;
                bottomLeft = rect.BottomLeft;
                return new RectangleGeometry(rect);
            }
            case EllipseShape e:
            {
                var rect = new Rect((e.Cx - e.Rx) * sx, (e.Cy - e.Ry) * sy, e.Rx * 2 * sx, e.Ry * 2 * sy);
                topLeft = rect.TopLeft;
                topRight = rect.TopRight;
                bottomLeft = rect.BottomLeft;
                return new EllipseGeometry(rect);
            }
            case PolygonShape p when p.Points.Count >= 3:
            {
                var geo = new StreamGeometry();
                double minX = double.MaxValue, minY = double.MaxValue, maxX = double.MinValue, maxY = double.MinValue;
                using (var ctx = geo.Open())
                {
                    var first = new Point(p.Points[0].X * sx, p.Points[0].Y * sy);
                    ctx.BeginFigure(first, isFilled: false);
                    minX = maxX = first.X;
                    minY = maxY = first.Y;

                    for (var i = 1; i < p.Points.Count; i++)
                    {
                        var pt = new Point(p.Points[i].X * sx, p.Points[i].Y * sy);
                        ctx.LineTo(pt);
                        if (pt.X < minX) minX = pt.X;
                        if (pt.X > maxX) maxX = pt.X;
                        if (pt.Y < minY) minY = pt.Y;
                        if (pt.Y > maxY) maxY = pt.Y;
                    }
                    ctx.EndFigure(isClosed: true);
                }
                topLeft = new Point(minX, minY);
                topRight = new Point(maxX, minY);
                bottomLeft = new Point(minX, maxY);
                return geo;
            }
            default:
                topLeft = default;
                topRight = default;
                bottomLeft = default;
                return null;
        }
    }
}
