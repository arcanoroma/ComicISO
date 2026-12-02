using ComicISO.Format.Models;
using SkiaSharp;

namespace ComicISO.Rendering;

/// <summary>
/// Geometry helpers for comic text regions (bounds, Skia paths, and horizontal
/// span calculation at a given Y coordinate for shape-aware word wrapping).
/// </summary>
public static class ShapeGeometry
{
    public static SKRect GetBounds(RegionShape shape) => shape switch
    {
        RectShape r => new SKRect((float)r.X, (float)r.Y, (float)(r.X + r.Width), (float)(r.Y + r.Height)),
        EllipseShape e => new SKRect((float)(e.Cx - e.Rx), (float)(e.Cy - e.Ry), (float)(e.Cx + e.Rx), (float)(e.Cy + e.Ry)),
        PolygonShape p when p.Points.Count > 0 => ComputePolygonBounds(p.Points),
        _ => SKRect.Empty
    };

    public static SKPath CreatePath(RegionShape shape)
    {
        using var builder = new SKPathBuilder();
        switch (shape)
        {
            case RectShape r:
                builder.AddRect(new SKRect((float)r.X, (float)r.Y, (float)(r.X + r.Width), (float)(r.Y + r.Height)));
                break;
            case EllipseShape e:
                builder.AddOval(new SKRect((float)(e.Cx - e.Rx), (float)(e.Cy - e.Ry), (float)(e.Cx + e.Rx), (float)(e.Cy + e.Ry)));
                break;
            case PolygonShape p when p.Points.Count > 0:
                builder.MoveTo((float)p.Points[0].X, (float)p.Points[0].Y);
                for (var i = 1; i < p.Points.Count; i++)
                    builder.LineTo((float)p.Points[i].X, (float)p.Points[i].Y);
                builder.Close();
                break;
        }
        return builder.Detach();
    }

    /// <summary>
    /// Computes the horizontal (left, right) span inside <paramref name="shape"/> at vertical coordinate <paramref name="y"/>,
    /// inset by <paramref name="padding"/>. Falls back to the padded bounding box if no intersection is found.
    /// </summary>
    public static (float Left, float Right) GetHorizontalSpanAtY(RegionShape shape, float y, RegionPadding? padding)
    {
        var padLeft = (float)(padding?.Left ?? 0);
        var padRight = (float)(padding?.Right ?? 0);

        switch (shape)
        {
            case RectShape r:
                return ((float)r.X + padLeft, (float)(r.X + r.Width) - padRight);

            case EllipseShape e when e.Rx > 0 && e.Ry > 0:
            {
                var dy = (y - (float)e.Cy) / (float)e.Ry;
                var clamped = Math.Clamp(dy, -0.95f, 0.95f);
                var halfW = (float)e.Rx * MathF.Sqrt(MathF.Max(0f, 1f - clamped * clamped));
                return ((float)e.Cx - halfW + padLeft, (float)e.Cx + halfW - padRight);
            }

            case PolygonShape p when p.Points.Count >= 3:
            {
                var xs = new List<float>();
                var pts = p.Points;
                for (var i = 0; i < pts.Count; i++)
                {
                    var a = pts[i];
                    var b = pts[(i + 1) % pts.Count];
                    if ((a.Y <= y && b.Y > y) || (b.Y <= y && a.Y > y))
                    {
                        var t = (y - (float)a.Y) / (float)(b.Y - a.Y);
                        xs.Add((float)a.X + t * (float)(b.X - a.X));
                    }
                }

                if (xs.Count >= 2)
                {
                    xs.Sort();
                    return (xs[0] + padLeft, xs[^1] - padRight);
                }

                var bounds = ComputePolygonBounds(pts);
                return (bounds.Left + padLeft, bounds.Right - padRight);
            }

            default:
            {
                var b = GetBounds(shape);
                return (b.Left + padLeft, b.Right - padRight);
            }
        }
    }

    private static SKRect ComputePolygonBounds(IReadOnlyList<Point2D> points)
    {
        var minX = float.MaxValue;
        var minY = float.MaxValue;
        var maxX = float.MinValue;
        var maxY = float.MinValue;

        foreach (var pt in points)
        {
            var x = (float)pt.X;
            var y = (float)pt.Y;
            if (x < minX) minX = x;
            if (y < minY) minY = y;
            if (x > maxX) maxX = x;
            if (y > maxY) maxY = y;
        }

        return new SKRect(minX, minY, maxX, maxY);
    }
}
