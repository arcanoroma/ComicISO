using ComicISO.Format.Models;
using SkiaSharp;

namespace ComicISO.AI;

/// <summary>
/// Built-in speech bubble and caption detector using SkiaSharp uniform-color region growing,
/// interior text-ink verification, and real contour polygon extraction.
/// Detects rectangular boxes, ellipses, organic speech bubbles, and thought clouds
/// on any uniform background color (white, cream, yellow, pastel, etc.) that contains lettering.
/// </summary>
public sealed class HeuristicBubbleDetector : IBubbleDetector
{
    private readonly byte _minBackgroundLuminance;
    private readonly int _colorTolerance;
    private readonly int _maxWorkingDimension;
    private readonly float _minAreaRatio;
    private readonly float _maxAreaRatio;
    private readonly float _minAspectRatio;
    private readonly float _maxAspectRatio;
    private readonly bool _requireTextInside;
    private readonly bool _excludeBorderTouching;

    public HeuristicBubbleDetector(
        byte minBackgroundLuminance = 155,
        int colorTolerance = 26,
        int maxWorkingDimension = 640,
        float minAreaRatio = 0.0025f,
        float maxAreaRatio = 0.30f,
        float minAspectRatio = 0.25f,
        float maxAspectRatio = 6.0f,
        bool requireTextInside = true,
        bool excludeBorderTouching = true)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(maxWorkingDimension, 64);

        _minBackgroundLuminance = minBackgroundLuminance;
        _colorTolerance = colorTolerance;
        _maxWorkingDimension = maxWorkingDimension;
        _minAreaRatio = minAreaRatio;
        _maxAreaRatio = maxAreaRatio;
        _minAspectRatio = minAspectRatio;
        _maxAspectRatio = maxAspectRatio;
        _requireTextInside = requireTextInside;
        _excludeBorderTouching = excludeBorderTouching;
    }

    /// <inheritdoc />
    public IReadOnlyList<DetectedBubble> DetectBubbles(byte[] pageImageBytes)
    {
        ArgumentNullException.ThrowIfNull(pageImageBytes);
        if (pageImageBytes.Length == 0)
            return [];

        using var data = SKData.CreateCopy(pageImageBytes);
        using var decoded = SKBitmap.Decode(data);
        if (decoded is null || decoded.Width <= 0 || decoded.Height <= 0)
            return [];

        var origW = decoded.Width;
        var origH = decoded.Height;
        var scale = MathF.Min(1f, (float)_maxWorkingDimension / Math.Max(origW, origH));
        var workW = Math.Max(1, (int)MathF.Round(origW * scale));
        var workH = Math.Max(1, (int)MathF.Round(origH * scale));

        using var workingBitmap = DownscaleBitmap(decoded, workW, workH);
        var pixels = workingBitmap.Pixels;
        var lum = new byte[workW * workH];
        for (var i = 0; i < pixels.Length; i++)
        {
            var c = pixels[i];
            lum[i] = (byte)(0.299 * c.Red + 0.587 * c.Green + 0.114 * c.Blue);
        }

        var visited = new bool[workW * workH];
        var queue = new Queue<int>(512);
        var componentPixels = new List<int>(512);

        var totalPixels = (float)(workW * workH);
        var invScaleX = (double)origW / workW;
        var invScaleY = (double)origH / workH;

        var candidates = new List<CandidateRegion>();

        for (var y = 1; y < workH - 1; y++)
        {
            var rowOffset = y * workW;
            for (var x = 1; x < workW - 1; x++)
            {
                var startIdx = rowOffset + x;
                if (visited[startIdx] || lum[startIdx] < _minBackgroundLuminance)
                    continue;

                var seed = pixels[startIdx];
                visited[startIdx] = true;
                queue.Clear();
                componentPixels.Clear();
                queue.Enqueue(startIdx);

                var minX = x;
                var maxX = x;
                var minY = y;
                var maxY = y;
                var touchesBorder = false;
                long sumR = 0, sumG = 0, sumB = 0;

                while (queue.Count > 0)
                {
                    var idx = queue.Dequeue();
                    componentPixels.Add(idx);

                    var c = pixels[idx];
                    sumR += c.Red;
                    sumG += c.Green;
                    sumB += c.Blue;

                    var cx = idx % workW;
                    var cy = idx / workW;
                    if (cx < minX) minX = cx;
                    if (cx > maxX) maxX = cx;
                    if (cy < minY) minY = cy;
                    if (cy > maxY) maxY = cy;
                    if (cx == 0 || cy == 0 || cx == workW - 1 || cy == workH - 1)
                        touchesBorder = true;

                    // 4-connected uniform-color neighbors
                    TryEnqueue(idx - 1, cx > 0);
                    TryEnqueue(idx + 1, cx < workW - 1);
                    TryEnqueue(idx - workW, cy > 0);
                    TryEnqueue(idx + workW, cy < workH - 1);

                    void TryEnqueue(int nIdx, bool inBounds)
                    {
                        if (!inBounds || visited[nIdx] || lum[nIdx] < _minBackgroundLuminance)
                            return;

                        var nc = pixels[nIdx];
                        if (Math.Abs(nc.Red - seed.Red) <= _colorTolerance &&
                            Math.Abs(nc.Green - seed.Green) <= _colorTolerance &&
                            Math.Abs(nc.Blue - seed.Blue) <= _colorTolerance)
                        {
                            visited[nIdx] = true;
                            queue.Enqueue(nIdx);
                        }
                    }
                }

                if (_excludeBorderTouching && touchesBorder)
                    continue;

                var boxW = maxX - minX + 1;
                var boxH = maxY - minY + 1;
                if (boxW < 14 || boxH < 10)
                    continue;

                var boxArea = (float)(boxW * boxH);
                var areaRatio = boxArea / totalPixels;
                if (areaRatio < _minAreaRatio || areaRatio > _maxAreaRatio)
                    continue;

                var aspect = (float)boxW / boxH;
                if (aspect < _minAspectRatio || aspect > _maxAspectRatio)
                    continue;

                // Build local binary mask of this component and fill interior holes (where dark text sits)
                var localMask = new bool[boxW * boxH];
                foreach (var idx in componentPixels)
                {
                    var lx = (idx % workW) - minX;
                    var ly = (idx / workW) - minY;
                    localMask[ly * boxW + lx] = true;
                }

                var filledMask = FillHoles(localMask, boxW, boxH);
                var filledCount = 0;
                for (var i = 0; i < filledMask.Length; i++)
                    if (filledMask[i]) filledCount++;

                var fillRatio = filledCount / boxArea;
                if (fillRatio < 0.35f)
                    continue;

                // Measure dark text ink pixels strictly inside the filled region
                var bgLum = (0.299 * (sumR / (double)componentPixels.Count)) +
                            (0.587 * (sumG / (double)componentPixels.Count)) +
                            (0.114 * (sumB / (double)componentPixels.Count));

                var darkInkCount = 0;
                var edgeTransitions = 0;
                var interiorPixels = 0;

                for (var ly = 2; ly < boxH - 2; ly++)
                {
                    var prevDark = false;
                    for (var lx = 2; lx < boxW - 2; lx++)
                    {
                        var lIdx = ly * boxW + lx;
                        if (!filledMask[lIdx])
                        {
                            prevDark = false;
                            continue;
                        }

                        interiorPixels++;
                        var gIdx = (minY + ly) * workW + (minX + lx);
                        var isDark = (bgLum - lum[gIdx]) >= 45.0;
                        if (isDark)
                            darkInkCount++;

                        if (isDark != prevDark)
                            edgeTransitions++;
                        prevDark = isDark;
                    }
                }

                var inkRatio = interiorPixels > 0 ? (float)darkInkCount / interiorPixels : 0f;

                if (_requireTextInside && (darkInkCount < 6 || edgeTransitions < 10 || inkRatio < 0.004f || inkRatio > 0.65f))
                    continue;

                // Erode inward by 2px so contours stay safely inside the white interior, protecting black borders
                var safeMask = ErodeMask(filledMask, boxW, boxH, radius: 2);
                var contourMask = CountTrue(safeMask) >= 36 ? safeMask : filledMask;

                // Classify shape: crisp rectangle vs polygon contour (ellipses, clouds, organic bubbles)
                var isRectangular = fillRatio >= 0.87f;
                RegionShape shape;
                RegionType suggestedType;

                if (isRectangular)
                {
                    var padX = Math.Min(6.0, boxW * invScaleX * 0.04);
                    var padY = Math.Min(6.0, boxH * invScaleY * 0.04);
                    shape = new RectShape(
                        minX * invScaleX + padX,
                        minY * invScaleY + padY,
                        Math.Max(10, boxW * invScaleX - 2 * padX),
                        Math.Max(10, boxH * invScaleY - 2 * padY));
                    suggestedType = RegionType.Caption;
                }
                else
                {
                    var contour = ExtractSimplifiedContour(contourMask, boxW, boxH, minX, minY, invScaleX, invScaleY);
                    shape = contour.Count >= 4
                        ? new PolygonShape(contour)
                        : new RectShape(minX * invScaleX + 4, minY * invScaleY + 4, Math.Max(10, boxW * invScaleX - 8), Math.Max(10, boxH * invScaleY - 8));
                    suggestedType = RegionType.Speech;
                }

                var confidence = Math.Clamp(0.55f + MathF.Min(0.30f, inkRatio * 2.5f) + fillRatio * 0.15f, 0.3f, 0.98f);
                candidates.Add(new CandidateRegion(
                    minX * invScaleX,
                    minY * invScaleY,
                    boxW * invScaleX,
                    boxH * invScaleY,
                    shape,
                    suggestedType,
                    confidence));
            }
        }

        var filtered = SuppressOverlapping(candidates, iouThreshold: 0.45);
        filtered.Sort((a, b) =>
        {
            var rowA = (int)(a.Y / Math.Max(1.0, origH * 0.10));
            var rowB = (int)(b.Y / Math.Max(1.0, origH * 0.10));
            var rowCmp = rowA.CompareTo(rowB);
            return rowCmp != 0 ? rowCmp : a.X.CompareTo(b.X);
        });

        return filtered
            .Select(c => new DetectedBubble(c.Shape, c.SuggestedType, c.Confidence))
            .ToList();
    }

    /// <summary>
    /// Fills interior holes (such as dark letters inside a speech bubble) by flood-filling
    /// background pixels from the outer frame of the local bounding box.
    /// </summary>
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

    /// <summary>
    /// Extracts a clean clockwise polygon approximating the real silhouette of the filled region
    /// (works for ellipses, rounded rectangles, organic speech bubbles, and thought clouds).
    /// </summary>
    private static List<Point2D> ExtractSimplifiedContour(
        bool[] filledMask,
        int boxW,
        int boxH,
        int minX,
        int minY,
        double invScaleX,
        double invScaleY)
    {
        var slices = Math.Clamp(boxH / 5, 8, 22);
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
                var py = (minY + ly) * invScaleY;
                leftEdge.Add(new Point2D((minX + firstX) * invScaleX, py));
                rightEdge.Add(new Point2D((minX + lastX) * invScaleX, py));
            }
        }

        var polygon = new List<Point2D>(rightEdge.Count + leftEdge.Count);
        polygon.AddRange(rightEdge);
        for (var i = leftEdge.Count - 1; i >= 0; i--)
            polygon.Add(leftEdge[i]);

        return polygon;
    }

    private static List<CandidateRegion> SuppressOverlapping(List<CandidateRegion> candidates, double iouThreshold)
    {
        var sorted = candidates.OrderByDescending(c => c.Confidence).ToList();
        var kept = new List<CandidateRegion>(sorted.Count);

        foreach (var cand in sorted)
        {
            var overlaps = kept.Any(k => ComputeIoU(k, cand) > iouThreshold || ContainsMostly(k, cand));
            if (!overlaps)
                kept.Add(cand);
        }

        return kept;
    }

    private static double ComputeIoU(CandidateRegion a, CandidateRegion b)
    {
        var x1 = Math.Max(a.X, b.X);
        var y1 = Math.Max(a.Y, b.Y);
        var x2 = Math.Min(a.X + a.Width, b.X + b.Width);
        var y2 = Math.Min(a.Y + a.Height, b.Y + b.Height);

        var inter = Math.Max(0, x2 - x1) * Math.Max(0, y2 - y1);
        var union = a.Width * a.Height + b.Width * b.Height - inter;
        return union > 0 ? inter / union : 0;
    }

    private static bool ContainsMostly(CandidateRegion outer, CandidateRegion inner)
    {
        var x1 = Math.Max(outer.X, inner.X);
        var y1 = Math.Max(outer.Y, inner.Y);
        var x2 = Math.Min(outer.X + outer.Width, inner.X + inner.Width);
        var y2 = Math.Min(outer.Y + outer.Height, inner.Y + inner.Height);

        var inter = Math.Max(0, x2 - x1) * Math.Max(0, y2 - y1);
        var innerArea = inner.Width * inner.Height;
        return innerArea > 0 && (inter / innerArea) > 0.75;
    }

    private static SKBitmap DownscaleBitmap(SKBitmap source, int targetW, int targetH)
    {
        var info = new SKImageInfo(targetW, targetH, SKColorType.Rgba8888, SKAlphaType.Premul);
        var resized = new SKBitmap(info);
        using var canvas = new SKCanvas(resized);
        using var img = SKImage.FromBitmap(source);
        canvas.DrawImage(img, new SKRect(0, 0, targetW, targetH), new SKSamplingOptions(SKFilterMode.Linear, SKMipmapMode.None));
        return resized;
    }

    private sealed record CandidateRegion(
        double X,
        double Y,
        double Width,
        double Height,
        RegionShape Shape,
        RegionType SuggestedType,
        float Confidence);
}
