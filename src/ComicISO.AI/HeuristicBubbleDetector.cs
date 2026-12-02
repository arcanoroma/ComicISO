using ComicISO.Format.Models;
using SkiaSharp;

namespace ComicISO.AI;

/// <summary>
/// Built-in zero-dependency speech bubble detector using SkiaSharp connected-component analysis
/// on a downscaled luminance map. Identifies bright enclosed speech bubbles and caption boxes
/// without requiring external AI model downloads.
/// </summary>
public sealed class HeuristicBubbleDetector : IBubbleDetector
{
    private readonly byte _luminanceThreshold;
    private readonly int _maxWorkingDimension;
    private readonly float _minAreaRatio;
    private readonly float _maxAreaRatio;
    private readonly float _minAspectRatio;
    private readonly float _maxAspectRatio;
    private readonly float _minFillRatio;
    private readonly bool _excludeBorderTouching;

    public HeuristicBubbleDetector(
        byte luminanceThreshold = 230,
        int maxWorkingDimension = 512,
        float minAreaRatio = 0.004f,
        float maxAreaRatio = 0.25f,
        float minAspectRatio = 0.35f,
        float maxAspectRatio = 4.0f,
        float minFillRatio = 0.38f,
        bool excludeBorderTouching = true)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(maxWorkingDimension, 32);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(minAreaRatio);
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(maxAreaRatio, minAreaRatio);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(minAspectRatio);
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(maxAspectRatio, minAspectRatio);

        _luminanceThreshold = luminanceThreshold;
        _maxWorkingDimension = maxWorkingDimension;
        _minAreaRatio = minAreaRatio;
        _maxAreaRatio = maxAreaRatio;
        _minAspectRatio = minAspectRatio;
        _maxAspectRatio = maxAspectRatio;
        _minFillRatio = minFillRatio;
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
        var brightMask = BuildBrightMask(workingBitmap, workW, workH);
        var visited = new bool[workW * workH];
        var queue = new Queue<int>(256);

        var totalPixels = (float)(workW * workH);
        var invScaleX = (double)origW / workW;
        var invScaleY = (double)origH / workH;

        var candidates = new List<CandidateBox>();

        for (var y = 0; y < workH; y++)
        {
            var rowOffset = y * workW;
            for (var x = 0; x < workW; x++)
            {
                var startIdx = rowOffset + x;
                if (!brightMask[startIdx] || visited[startIdx])
                    continue;

                var minX = x;
                var maxX = x;
                var minY = y;
                var maxY = y;
                var pixelCount = 0;
                var touchesBorder = false;

                visited[startIdx] = true;
                queue.Enqueue(startIdx);

                while (queue.Count > 0)
                {
                    var idx = queue.Dequeue();
                    var cx = idx % workW;
                    var cy = idx / workW;

                    pixelCount++;
                    if (cx < minX) minX = cx;
                    if (cx > maxX) maxX = cx;
                    if (cy < minY) minY = cy;
                    if (cy > maxY) maxY = cy;

                    if (cx == 0 || cy == 0 || cx == workW - 1 || cy == workH - 1)
                        touchesBorder = true;

                    // 4-connected neighbors
                    if (cx > 0)
                    {
                        var n = idx - 1;
                        if (brightMask[n] && !visited[n])
                        {
                            visited[n] = true;
                            queue.Enqueue(n);
                        }
                    }

                    if (cx < workW - 1)
                    {
                        var n = idx + 1;
                        if (brightMask[n] && !visited[n])
                        {
                            visited[n] = true;
                            queue.Enqueue(n);
                        }
                    }

                    if (cy > 0)
                    {
                        var n = idx - workW;
                        if (brightMask[n] && !visited[n])
                        {
                            visited[n] = true;
                            queue.Enqueue(n);
                        }
                    }

                    if (cy < workH - 1)
                    {
                        var n = idx + workW;
                        if (brightMask[n] && !visited[n])
                        {
                            visited[n] = true;
                            queue.Enqueue(n);
                        }
                    }
                }

                if (_excludeBorderTouching && touchesBorder)
                    continue;

                var boxW = maxX - minX + 1;
                var boxH = maxY - minY + 1;
                if (boxW < 8 || boxH < 8)
                    continue;

                var boxArea = (float)(boxW * boxH);
                var areaRatio = boxArea / totalPixels;
                if (areaRatio < _minAreaRatio || areaRatio > _maxAreaRatio)
                    continue;

                var aspectRatio = (float)boxW / boxH;
                if (aspectRatio < _minAspectRatio || aspectRatio > _maxAspectRatio)
                    continue;

                var fillRatio = pixelCount / boxArea;
                if (fillRatio < _minFillRatio)
                    continue;

                var rx1 = minX * invScaleX;
                var ry1 = minY * invScaleY;
                var rx2 = (maxX + 1) * invScaleX;
                var ry2 = (maxY + 1) * invScaleY;

                // Very rectangular regions are usually narration captions; rounder ones are speech bubbles.
                var isCaption = fillRatio >= 0.86f;
                var type = isCaption ? RegionType.Caption : RegionType.Speech;
                RegionShape shape = isCaption
                    ? new RectShape(rx1, ry1, rx2 - rx1, ry2 - ry1)
                    : new EllipseShape(
                        (rx1 + rx2) * 0.5,
                        (ry1 + ry2) * 0.5,
                        (rx2 - rx1) * 0.5,
                        (ry2 - ry1) * 0.5);

                // Score confidence based on how well fill ratio matches an ellipse (~0.785) or caption (~0.95).
                var targetFill = isCaption ? 0.94f : 0.72f;
                var fillScore = 1f - MathF.Min(1f, MathF.Abs(fillRatio - targetFill) / 0.5f);
                var confidence = Math.Clamp(0.50f + 0.42f * fillScore, 0.50f, 0.95f);

                candidates.Add(new CandidateBox(
                    (float)rx1,
                    (float)ry1,
                    (float)rx2,
                    (float)ry2,
                    new DetectedBubble(shape, type, confidence)));
            }
        }

        // Suppress heavily overlapping detections, keeping higher-confidence boxes.
        candidates.Sort((a, b) => b.Bubble.Confidence.CompareTo(a.Bubble.Confidence));
        var kept = new List<CandidateBox>(candidates.Count);
        foreach (var cand in candidates)
        {
            var overlaps = false;
            foreach (var existing in kept)
            {
                if (ComputeIoU(cand, existing) > 0.5f)
                {
                    overlaps = true;
                    break;
                }
            }

            if (!overlaps)
                kept.Add(cand);
        }

        // Sort into natural top-to-bottom, left-to-right reading order using row bands.
        var rowBand = MathF.Max(20f, origH * 0.06f);
        kept.Sort((a, b) =>
        {
            var bandA = (int)(a.Y1 / rowBand);
            var bandB = (int)(b.Y1 / rowBand);
            var cmp = bandA.CompareTo(bandB);
            return cmp != 0 ? cmp : a.X1.CompareTo(b.X1);
        });

        var result = new List<DetectedBubble>(kept.Count);
        foreach (var item in kept)
            result.Add(item.Bubble);

        return result;
    }

    private static SKBitmap DownscaleBitmap(SKBitmap source, int targetWidth, int targetHeight)
    {
        var info = new SKImageInfo(targetWidth, targetHeight, SKColorType.Rgba8888, SKAlphaType.Premul);
        using var surface = SKSurface.Create(info);
        var canvas = surface.Canvas;
        canvas.Clear(SKColors.Black);

        using var image = SKImage.FromBitmap(source);
        var destRect = new SKRect(0, 0, targetWidth, targetHeight);
        canvas.DrawImage(image, destRect, new SKSamplingOptions(SKFilterMode.Linear, SKMipmapMode.None));

        using var snapshot = surface.Snapshot();
        return SKBitmap.FromImage(snapshot);
    }

    private bool[] BuildBrightMask(SKBitmap bitmap, int width, int height)
    {
        var mask = new bool[width * height];
        for (var y = 0; y < height; y++)
        {
            var rowOffset = y * width;
            for (var x = 0; x < width; x++)
            {
                var px = bitmap.GetPixel(x, y);
                var lum = (byte)(0.299f * px.Red + 0.587f * px.Green + 0.114f * px.Blue);
                mask[rowOffset + x] = lum >= _luminanceThreshold;
            }
        }

        return mask;
    }

    private static float ComputeIoU(CandidateBox a, CandidateBox b)
    {
        var ix1 = MathF.Max(a.X1, b.X1);
        var iy1 = MathF.Max(a.Y1, b.Y1);
        var ix2 = MathF.Min(a.X2, b.X2);
        var iy2 = MathF.Min(a.Y2, b.Y2);

        var iw = MathF.Max(0f, ix2 - ix1);
        var ih = MathF.Max(0f, iy2 - iy1);
        var intersection = iw * ih;
        if (intersection <= 0f)
            return 0f;

        var areaA = (a.X2 - a.X1) * (a.Y2 - a.Y1);
        var areaB = (b.X2 - b.X1) * (b.Y2 - b.Y1);
        var union = areaA + areaB - intersection;
        return union > 0f ? intersection / union : 0f;
    }

    private readonly record struct CandidateBox(float X1, float Y1, float X2, float Y2, DetectedBubble Bubble);
}
