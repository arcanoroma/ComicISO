using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Threading;
using ComicISO.Format.Models;

namespace ComicISO.Editor;

/// <summary>
/// Active operation phase rendered as a color-coded spinning ring around the cursor:
/// Yellow = tracing contour, Blue = running OCR, Green = translating text.
/// </summary>
public enum PointerSpinnerPhase
{
    None,
    TracingContour,
    RunningOcr,
    Translating
}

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
/// - ID badge pills at top-left of each contour
/// - A clickable red "✕" delete button at top-right of the selected contour
/// - Live cubic Bézier / polygon Pen Tool anchors, handles, and curve preview
/// </summary>
public sealed class RegionOverlayControl : Control
{
    private readonly DispatcherTimer _timer;
    private double _dashOffset;
    private double _spinnerAngle;
    private Point? _deleteButtonCenter;
    private const double DeleteButtonRadius = 11.0;

    public IReadOnlyList<TextRegion> Regions { get; set; } = [];
    public TextRegion? SelectedRegion { get; set; }
    public IReadOnlyList<PenAnchor> PenAnchors { get; set; } = [];
    public Point2D? PenHoverPoint { get; set; }
    public bool PenHoverClosesPath { get; set; }
    public PointerSpinnerPhase SpinnerPhase { get; set; } = PointerSpinnerPhase.None;
    public Point? SpinnerPosition { get; set; }
    public double PageWidth { get; set; } = 1;
    public double PageHeight { get; set; } = 1;
    public bool ShowOutlines { get; set; } = true;

    public RegionOverlayControl()
    {
        IsHitTestVisible = false;
        _timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(33) };
        _timer.Tick += (_, _) =>
        {
            var hasSpinner = SpinnerPhase != PointerSpinnerPhase.None;
            var hasOutlines = ShowOutlines && (Regions.Count > 0 || PenAnchors.Count > 0);
            if (!hasSpinner && !hasOutlines)
                return;

            if (hasOutlines)
                _dashOffset = (_dashOffset + 0.9) % 24.0;
            if (hasSpinner)
                _spinnerAngle = (_spinnerAngle + 14.0) % 360.0;

            InvalidateVisual();
        };
        _timer.Start();
    }

    /// <summary>
    /// Returns true if the pointer position (in control coordinates) hits the red "✕"
    /// delete button drawn at the top-right corner of the currently selected contour.
    /// </summary>
    public bool HitTestDeleteButton(Point controlPos)
    {
        if (!ShowOutlines || SelectedRegion is null || _deleteButtonCenter is null)
            return false;

        var dx = controlPos.X - _deleteButtonCenter.Value.X;
        var dy = controlPos.Y - _deleteButtonCenter.Value.Y;
        return (dx * dx + dy * dy) <= (DeleteButtonRadius + 4) * (DeleteButtonRadius + 4);
    }

    public override void Render(DrawingContext context)
    {
        base.Render(context);
        _deleteButtonCenter = null;

        if (!ShowOutlines || PageWidth <= 0 || PageHeight <= 0 || Bounds.Width <= 0 || Bounds.Height <= 0)
        {
            DrawPointerSpinner(context);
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
            DrawShape(context, region.Shape, scaleX, scaleY, darkBacking, isSelected ? selectedAnts : normalAnts, region.Id, isSelected);
        }

        if (PenAnchors.Count > 0)
        {
            DrawPenPreview(context, scaleX, scaleY);
        }

        DrawPointerSpinner(context);
    }

    private void DrawPointerSpinner(DrawingContext context)
    {
        if (SpinnerPhase == PointerSpinnerPhase.None || Bounds.Width <= 0 || Bounds.Height <= 0)
            return;

        var center = SpinnerPosition ?? new Point(Bounds.Width / 2.0, Bounds.Height / 2.0);
        var color = SpinnerPhase switch
        {
            PointerSpinnerPhase.TracingContour => Color.FromRgb(255, 208, 0),   // Yellow
            PointerSpinnerPhase.RunningOcr => Color.FromRgb(59, 155, 255),      // Blue
            PointerSpinnerPhase.Translating => Color.FromRgb(46, 230, 107),     // Green
            _ => Colors.White
        };

        const double radius = 15.0;

        // Subtle dark halo so the spinning ring is always visible on both white bubbles and dark art
        var trackPen = new Pen(new SolidColorBrush(Color.FromArgb(150, 12, 14, 20)), 5.0);
        context.DrawEllipse(null, trackPen, center, radius, radius);

        // Draw a crisp 250-degree rotating arc around the cursor
        const double sweepDeg = 250.0;
        const int segments = 18;
        var arcGeo = new StreamGeometry();
        using (var ctx = arcGeo.Open())
        {
            for (var i = 0; i <= segments; i++)
            {
                var rad = (_spinnerAngle + sweepDeg * i / segments) * Math.PI / 180.0;
                var pt = new Point(center.X + radius * Math.Cos(rad), center.Y + radius * Math.Sin(rad));
                if (i == 0)
                    ctx.BeginFigure(pt, isFilled: false);
                else
                    ctx.LineTo(pt);
            }
            ctx.EndFigure(isClosed: false);
        }

        var arcPen = new Pen(new SolidColorBrush(color), 3.4, lineCap: PenLineCap.Round);
        context.DrawGeometry(null, arcPen, arcGeo);
    }

    private void DrawShape(
        DrawingContext context,
        RegionShape shape,
        double scaleX,
        double scaleY,
        Pen backingPen,
        Pen antsPen,
        string? label,
        bool isSelected)
    {
        var geometry = BuildGeometry(shape, scaleX, scaleY, out var topLeft, out var topRight);
        if (geometry is null)
            return;

        context.DrawGeometry(null, backingPen, geometry);
        context.DrawGeometry(null, antsPen, geometry);

        if (!string.IsNullOrWhiteSpace(label))
            DrawIdBadge(context, label, topLeft, isSelected);

        if (isSelected)
            DrawDeleteButton(context, topRight);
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

        // Draw handles and anchor nodes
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

    /// <summary>
    /// Converts a closed sequence of <see cref="PenAnchor"/>s (mixing sharp polygon corners
    /// and smooth cubic Bézier segments) into a high-fidelity <see cref="PolygonShape"/>.
    /// </summary>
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

    private static void DrawIdBadge(DrawingContext context, string id, Point anchor, bool isSelected)
    {
        IBrush fg = isSelected ? Brushes.Black : new SolidColorBrush(Color.FromRgb(0, 225, 255));
        var bg = isSelected
            ? new SolidColorBrush(Color.FromArgb(240, 255, 200, 0))
            : new SolidColorBrush(Color.FromArgb(215, 18, 22, 30));

        var formatted = new FormattedText(
            id,
            System.Globalization.CultureInfo.InvariantCulture,
            FlowDirection.LeftToRight,
            new Typeface(FontFamily.Default, FontStyle.Normal, FontWeight.Bold),
            11,
            fg);

        const double padX = 5;
        const double padY = 2;
        var badgeW = formatted.Width + padX * 2;
        var badgeH = formatted.Height + padY * 2;
        var bx = Math.Max(2, anchor.X);
        var by = Math.Max(2, anchor.Y - badgeH - 2);

        var rect = new Rect(bx, by, badgeW, badgeH);
        context.DrawRectangle(bg, null, rect, 4, 4);
        context.DrawText(formatted, new Point(bx + padX, by + padY));
    }

    private static Geometry? BuildGeometry(RegionShape shape, double sx, double sy, out Point topLeft, out Point topRight)
    {
        switch (shape)
        {
            case RectShape r:
            {
                var rect = new Rect(r.X * sx, r.Y * sy, r.Width * sx, r.Height * sy);
                topLeft = rect.TopLeft;
                topRight = rect.TopRight;
                return new RectangleGeometry(rect);
            }
            case EllipseShape e:
            {
                var rect = new Rect((e.Cx - e.Rx) * sx, (e.Cy - e.Ry) * sy, e.Rx * 2 * sx, e.Ry * 2 * sy);
                topLeft = rect.TopLeft;
                topRight = rect.TopRight;
                return new EllipseGeometry(rect);
            }
            case PolygonShape p when p.Points.Count >= 3:
            {
                var geo = new StreamGeometry();
                double minX = double.MaxValue, minY = double.MaxValue, maxX = double.MinValue;
                using (var ctx = geo.Open())
                {
                    var first = new Point(p.Points[0].X * sx, p.Points[0].Y * sy);
                    ctx.BeginFigure(first, isFilled: false);
                    minX = maxX = first.X;
                    minY = first.Y;

                    for (var i = 1; i < p.Points.Count; i++)
                    {
                        var pt = new Point(p.Points[i].X * sx, p.Points[i].Y * sy);
                        ctx.LineTo(pt);
                        if (pt.X < minX) minX = pt.X;
                        if (pt.X > maxX) maxX = pt.X;
                        if (pt.Y < minY) minY = pt.Y;
                    }
                    ctx.EndFigure(isClosed: true);
                }
                topLeft = new Point(minX, minY);
                topRight = new Point(maxX, minY);
                return geo;
            }
            default:
                topLeft = default;
                topRight = default;
                return null;
        }
    }
}
