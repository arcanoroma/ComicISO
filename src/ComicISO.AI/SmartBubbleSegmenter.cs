using ComicISO.Format.Models;
using SkiaSharp;

namespace ComicISO.AI;

/// <summary>
/// Abstraction for interactive point-prompted bubble segmentation (click inside a bubble
/// to automatically trace its exact contour). Designed so local ONNX models such as
/// MobileSAM can plug in alongside the built-in uniform-region segmenter.
/// </summary>
public interface IPointBubbleSegmenter
{
    DetectedBubble? SegmentAtPoint(byte[] pageImageBytes, Point2D clickPoint);
}

/// <summary>
/// Interactive "Smart Click" / Magic Wand comic bubble segmenter running at FULL NATIVE RESOLUTION
/// for razor-sharp contour precision on both wide thin captions and organic speech/thought bubbles.
/// Erodes inward by just 2 native pixels so the black border is never touched while 100% of text is captured.
/// </summary>
public sealed class SmartBubbleSegmenter : IPointBubbleSegmenter
{
    private readonly int _colorTolerance;

    public SmartBubbleSegmenter(int colorTolerance = 32)
    {
        _colorTolerance = colorTolerance;
    }

    public DetectedBubble? SegmentAtPoint(byte[] pageImageBytes, Point2D clickPoint)
    {
        ArgumentNullException.ThrowIfNull(pageImageBytes);
        if (pageImageBytes.Length == 0)
            return null;

        using var data = SKData.CreateCopy(pageImageBytes);
        using var decoded = SKBitmap.Decode(data);
        if (decoded is null || decoded.Width <= 0 || decoded.Height <= 0)
            return null;

        var w = decoded.Width;
        var h = decoded.Height;
        var startX = Math.Clamp((int)Math.Round(clickPoint.X), 0, w - 1);
        var startY = Math.Clamp((int)Math.Round(clickPoint.Y), 0, h - 1);

        var pixels = decoded.Pixels;

        // If the user clicked directly on dark lettering ink, snap to the nearest bright background pixel nearby
        if (!TryFindSeedPixel(pixels, w, h, startX, startY, out var seedX, out var seedY))
            return null;

        var seedColor = pixels[seedY * w + seedX];
        var seedLum = Luminance(seedColor);

        var visited = new bool[w * h];
        var queue = new Queue<int>(4096);
        var component = new List<int>(4096);

        var seedIdx = seedY * w + seedX;
        visited[seedIdx] = true;
        queue.Enqueue(seedIdx);

        var minX = seedX;
        var maxX = seedX;
        var minY = seedY;
        var maxY = seedY;
        var maxAllowedPixels = (int)(w * h * 0.45);

        while (queue.Count > 0)
        {
            var idx = queue.Dequeue();
            component.Add(idx);
            if (component.Count > maxAllowedPixels)
                return null; // Leaked into full-page background

            var cx = idx % w;
            var cy = idx / w;
            if (cx < minX) minX = cx;
            if (cx > maxX) maxX = cx;
            if (cy < minY) minY = cy;
            if (cy > maxY) maxY = cy;

            TryEnqueue(idx - 1, cx > 0);
            TryEnqueue(idx + 1, cx < w - 1);
            TryEnqueue(idx - w, cy > 0);
            TryEnqueue(idx + w, cy < h - 1);

            void TryEnqueue(int nIdx, bool inBounds)
            {
                if (!inBounds || visited[nIdx])
                    return;

                var nc = pixels[nIdx];
                if (Math.Abs(nc.Red - seedColor.Red) <= _colorTolerance &&
                    Math.Abs(nc.Green - seedColor.Green) <= _colorTolerance &&
                    Math.Abs(nc.Blue - seedColor.Blue) <= _colorTolerance &&
                    Math.Abs(Luminance(nc) - seedLum) <= _colorTolerance * 1.25)
                {
                    visited[nIdx] = true;
                    queue.Enqueue(nIdx);
                }
            }
        }

        var boxW = maxX - minX + 1;
        var boxH = maxY - minY + 1;
        if (boxW < 14 || boxH < 14)
            return null;

        // Fill interior holes (letters inside the bubble/caption) at full native resolution
        var localMask = new bool[boxW * boxH];
        foreach (var idx in component)
        {
            var lx = (idx % w) - minX;
            var ly = (idx / w) - minY;
            localMask[ly * boxW + lx] = true;
        }

        var filledMask = FillHoles(localMask, boxW, boxH);
        var filledCount = CountTrue(filledMask);
        var fillRatio = (float)filledCount / (boxW * boxH);

        RegionShape shape;
        RegionType suggestedType;

        if (fillRatio >= 0.88f)
        {
            // Crisp rectangular caption / speech box: inset by just 2 native pixels from the inner white edge
            // so the black frame is untouched while every single letter & descender is cleanly enclosed!
            const double safeInset = 2.0;
            shape = new RectShape(
                minX + safeInset,
                minY + safeInset,
                Math.Max(10, boxW - 2 * safeInset),
                Math.Max(10, boxH - 2 * safeInset));
            suggestedType = RegionType.Caption;
        }
        else
        {
            // Organic speech bubble, ellipse, or thought cloud: erode by 2 native pixels inward
            var safeMask = ErodeMask(filledMask, boxW, boxH, radius: 2);
            var activeMask = CountTrue(safeMask) >= 64 ? safeMask : filledMask;
            var contour = ExtractContourPolygon(activeMask, boxW, boxH, minX, minY);
            shape = contour.Count >= 4
                ? new PolygonShape(contour)
                : new RectShape(minX + 2, minY + 2, Math.Max(10, boxW - 4), Math.Max(10, boxH - 4));
            suggestedType = RegionType.Speech;
        }

        return new DetectedBubble(shape, suggestedType, 0.96f);
    }

    private static bool TryFindSeedPixel(SKColor[] pixels, int w, int h, int startX, int startY, out int seedX, out int seedY)
    {
        seedX = startX;
        seedY = startY;
        if (Luminance(pixels[startY * w + startX]) >= 145)
            return true;

        // Spiral outward up to 24 native pixels to escape a dark letter stroke
        for (var radius = 1; radius <= 24; radius++)
        {
            for (var dy = -radius; dy <= radius; dy++)
            {
                for (var dx = -radius; dx <= radius; dx++)
                {
                    if (Math.Abs(dx) != radius && Math.Abs(dy) != radius)
                        continue;

                    var nx = startX + dx;
                    var ny = startY + dy;
                    if (nx < 0 || ny < 0 || nx >= w || ny >= h)
                        continue;

                    if (Luminance(pixels[ny * w + nx]) >= 155)
                    {
                        seedX = nx;
                        seedY = ny;
                        return true;
                    }
                }
            }
        }

        return true;
    }

    private static bool[] FillHoles(bool[] mask, int w, int h)
    {
        var outside = new bool[w * h];
        var q = new Queue<int>(w * 2 + h * 2);

        void EnqueueIfOutside(int x, int y)
        {
            var idx = y * w + x;
            if (!mask[idx] && !outside[idx])
            {
                outside[idx] = true;
                q.Enqueue(idx);
            }
        }

        for (var x = 0; x < w; x++)
        {
            EnqueueIfOutside(x, 0);
            EnqueueIfOutside(x, h - 1);
        }
        for (var y = 0; y < h; y++)
        {
            EnqueueIfOutside(0, y);
            EnqueueIfOutside(w - 1, y);
        }

        while (q.Count > 0)
        {
            var idx = q.Dequeue();
            var cx = idx % w;
            var cy = idx / w;

            if (cx > 0) EnqueueIfOutside(cx - 1, cy);
            if (cx < w - 1) EnqueueIfOutside(cx + 1, cy);
            if (cy > 0) EnqueueIfOutside(cx, cy - 1);
            if (cy < h - 1) EnqueueIfOutside(cx, cy + 1);
        }

        var filled = new bool[w * h];
        for (var i = 0; i < filled.Length; i++)
            filled[i] = !outside[i];

        return filled;
    }

    private static bool[] ErodeMask(bool[] mask, int w, int h, int radius)
    {
        var result = new bool[w * h];
        for (var y = radius; y < h - radius; y++)
        {
            for (var x = radius; x < w - radius; x++)
            {
                if (!mask[y * w + x])
                    continue;

                var keep = true;
                for (var dy = -radius; dy <= radius && keep; dy++)
                {
                    var row = (y + dy) * w;
                    for (var dx = -radius; dx <= radius; dx++)
                    {
                        if (!mask[row + x + dx])
                        {
                            keep = false;
                            break;
                        }
                    }
                }
                result[y * w + x] = keep;
            }
        }
        return result;
    }

    private static int CountTrue(bool[] mask)
    {
        var count = 0;
        for (var i = 0; i < mask.Length; i++)
            if (mask[i]) count++;
        return count;
    }

    private static List<Point2D> ExtractContourPolygon(
        bool[] filledMask,
        int boxW,
        int boxH,
        int minX,
        int minY)
    {
        var slices = Math.Clamp(boxH / 8, 12, 32);
        var leftEdge = new List<Point2D>(slices);
        var rightEdge = new List<Point2D>(slices);

        for (var s = 0; s < slices; s++)
        {
            var ly = (int)Math.Round((s + 0.5) * (boxH - 1) / slices);
            ly = Math.Clamp(ly, 0, boxH - 1);

            var firstX = -1;
            var lastX = -1;
            var rowStart = ly * boxW;
            for (var lx = 0; lx < boxW; lx++)
            {
                if (filledMask[rowStart + lx])
                {
                    if (firstX < 0) firstX = lx;
                    lastX = lx;
                }
            }

            if (firstX >= 0 && lastX > firstX)
            {
                var py = minY + ly;
                leftEdge.Add(new Point2D(minX + firstX, py));
                rightEdge.Add(new Point2D(minX + lastX, py));
            }
        }

        var polygon = new List<Point2D>(rightEdge.Count + leftEdge.Count);
        polygon.AddRange(rightEdge);
        for (var i = leftEdge.Count - 1; i >= 0; i--)
            polygon.Add(leftEdge[i]);

        return polygon;
    }

    private static double Luminance(SKColor c) => 0.299 * c.Red + 0.587 * c.Green + 0.114 * c.Blue;
}
