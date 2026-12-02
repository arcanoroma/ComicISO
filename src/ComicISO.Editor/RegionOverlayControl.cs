using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Threading;
using ComicISO.Format.Models;

namespace ComicISO.Editor;

/// <summary>
/// Lightweight transparent overlay rendered on top of the comic page canvas that draws
/// animated "marching ants" dashed outlines for all regions (rectangles, ellipses, polygons,
/// and thought clouds) plus live drag-to-draw previews at 60 FPS with zero bitmap re-encoding.
/// </summary>
public sealed class RegionOverlayControl : Control
{
    private readonly DispatcherTimer _timer;
    private double _dashOffset;

    public IReadOnlyList<TextRegion> Regions { get; set; } = [];
    public TextRegion? SelectedRegion { get; set; }
    public RegionShape? PreviewShape { get; set; }
    public double PageWidth { get; set; } = 1;
    public double PageHeight { get; set; } = 1;
    public bool ShowOutlines { get; set; } = true;

    public RegionOverlayControl()
    {
        IsHitTestVisible = false;
        _timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(55) };
        _timer.Tick += (_, _) =>
        {
            if (!ShowOutlines || (Regions.Count == 0 && PreviewShape is null))
                return;

            _dashOffset = (_dashOffset + 1.2) % 24.0;
            InvalidateVisual();
        };
        _timer.Start();
    }

    public override void Render(DrawingContext context)
    {
        base.Render(context);
        if (!ShowOutlines || PageWidth <= 0 || PageHeight <= 0 || Bounds.Width <= 0 || Bounds.Height <= 0)
            return;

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
        var previewAnts = new Pen(
            new SolidColorBrush(Color.FromArgb(255, 80, 255, 140)),
            2.4,
            new DashStyle([5, 4], -_dashOffset * 1.6));

        foreach (var region in Regions)
        {
            var isSelected = ReferenceEquals(region, SelectedRegion);
            DrawShape(context, region.Shape, scaleX, scaleY, region.Rotation, darkBacking, isSelected ? selectedAnts : normalAnts, region.Id, isSelected);
        }

        if (PreviewShape is not null)
        {
            DrawShape(context, PreviewShape, scaleX, scaleY, 0, darkBacking, previewAnts, label: null, isSelected: false);
        }
    }

    private static void DrawShape(
        DrawingContext context,
        RegionShape shape,
        double scaleX,
        double scaleY,
        double rotationDegrees,
        Pen backingPen,
        Pen antsPen,
        string? label,
        bool isSelected)
    {
        var geometry = BuildGeometry(shape, scaleX, scaleY, out var center, out var topLeft);
        if (geometry is null)
            return;

        if (Math.Abs(rotationDegrees) > 0.01)
        {
            var rad = rotationDegrees * Math.PI / 180.0;
            var transform = Matrix.CreateTranslation(-center.X, -center.Y)
                            * Matrix.CreateRotation(rad)
                            * Matrix.CreateTranslation(center.X, center.Y);
            using (context.PushTransform(transform))
            {
                context.DrawGeometry(null, backingPen, geometry);
                context.DrawGeometry(null, antsPen, geometry);
            }
        }
        else
        {
            context.DrawGeometry(null, backingPen, geometry);
            context.DrawGeometry(null, antsPen, geometry);
        }

        if (!string.IsNullOrWhiteSpace(label))
            DrawIdBadge(context, label, topLeft, isSelected);
    }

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

    private static Geometry? BuildGeometry(RegionShape shape, double sx, double sy, out Point center, out Point topLeft)
    {
        switch (shape)
        {
            case RectShape r:
            {
                var rect = new Rect(r.X * sx, r.Y * sy, r.Width * sx, r.Height * sy);
                center = rect.Center;
                topLeft = rect.TopLeft;
                return new RectangleGeometry(rect);
            }
            case EllipseShape e:
            {
                var rect = new Rect((e.Cx - e.Rx) * sx, (e.Cy - e.Ry) * sy, e.Rx * 2 * sx, e.Ry * 2 * sy);
                center = rect.Center;
                topLeft = rect.TopLeft;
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
                center = new Point((minX + maxX) / 2.0, (minY + maxY) / 2.0);
                topLeft = new Point(minX, minY);
                return geo;
            }
            default:
                center = default;
                topLeft = default;
                return null;
        }
    }

    /// <summary>
    /// Generates a scalloped multi-lobe thought cloud ("nuvoletta") polygon inside the given bounding box.
    /// </summary>
    public static PolygonShape CreateThoughtCloud(double x, double y, double width, double height, int lobes = 12)
    {
        var cx = x + width / 2.0;
        var cy = y + height / 2.0;
        var rx = width / 2.0;
        var ry = height / 2.0;

        var totalSamples = lobes * 5;
        var points = new List<Point2D>(totalSamples);

        for (var i = 0; i < totalSamples; i++)
        {
            var angle = 2.0 * Math.PI * i / totalSamples;
            // Scalloped puffy cloud silhouette using abs(sin) modulation
            var puff = 0.86 + 0.14 * Math.Abs(Math.Sin(angle * lobes * 0.5));
            var px = cx + rx * puff * Math.Cos(angle);
            var py = cy + ry * puff * Math.Sin(angle);
            points.Add(new Point2D(px, py));
        }

        return new PolygonShape(points);
    }
}
