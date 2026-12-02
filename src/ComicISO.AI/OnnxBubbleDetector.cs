using ComicISO.Format.Models;
using Microsoft.ML.OnnxRuntime;
using Microsoft.ML.OnnxRuntime.Tensors;
using SkiaSharp;

namespace ComicISO.AI;

/// <summary>
/// ONNX Runtime-backed comic speech bubble detector supporting standard YOLO-style
/// object detection models with <c>[1, N, 5+]</c> or <c>[1, 5+, N]</c> output tensors.
/// </summary>
public sealed class OnnxBubbleDetector : IBubbleDetector, IDisposable
{
    private readonly InferenceSession _session;
    private readonly string _inputName;
    private readonly float _confidenceThreshold;
    private readonly float _iouThreshold;
    private readonly int _inputSize;
    private bool _disposed;

    /// <summary>
    /// Initializes a new <see cref="OnnxBubbleDetector"/> from a local <c>.onnx</c> model file.
    /// </summary>
    /// <param name="modelPath">Path to the YOLO-compatible ONNX detection model.</param>
    /// <param name="confidenceThreshold">Minimum detection confidence in [0, 1].</param>
    /// <param name="iouThreshold">IoU threshold used during Non-Maximum Suppression.</param>
    /// <param name="inputSize">Square model input resolution (default 640x640).</param>
    /// <param name="sessionOptions">Optional ONNX Runtime session options (e.g., GPU/DirectML providers).</param>
    public OnnxBubbleDetector(
        string modelPath,
        float confidenceThreshold = 0.35f,
        float iouThreshold = 0.45f,
        int inputSize = 640,
        SessionOptions? sessionOptions = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(modelPath);
        if (!File.Exists(modelPath))
            throw new FileNotFoundException("ONNX bubble detection model file was not found.", modelPath);

        ArgumentOutOfRangeException.ThrowIfLessThan(inputSize, 32);

        _session = sessionOptions is null
            ? new InferenceSession(modelPath)
            : new InferenceSession(modelPath, sessionOptions);
        _inputName = _session.InputMetadata.Keys.First();
        _confidenceThreshold = Math.Clamp(confidenceThreshold, 0.01f, 0.99f);
        _iouThreshold = Math.Clamp(iouThreshold, 0.05f, 0.99f);
        _inputSize = inputSize;
    }

    /// <inheritdoc />
    public IReadOnlyList<DetectedBubble> DetectBubbles(byte[] pageImageBytes)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        ArgumentNullException.ThrowIfNull(pageImageBytes);
        if (pageImageBytes.Length == 0)
            return [];

        using var data = SKData.CreateCopy(pageImageBytes);
        using var decoded = SKBitmap.Decode(data);
        if (decoded is null || decoded.Width <= 0 || decoded.Height <= 0)
            return [];

        var (tensor, scale, padX, padY) = PrepareLetterboxTensor(decoded, _inputSize);

        var inputs = new List<NamedOnnxValue>(1)
        {
            NamedOnnxValue.CreateFromTensor(_inputName, tensor)
        };

        using var results = _session.Run(inputs);
        var output = results.FirstOrDefault()?.AsTensor<float>();
        if (output is null)
            return [];

        var rawDetections = ParseYoloOutput(output, decoded.Width, decoded.Height, scale, padX, padY);
        var kept = ApplyNms(rawDetections, _iouThreshold);

        var bubbles = new List<DetectedBubble>(kept.Count);
        foreach (var det in kept)
        {
            var type = MapClassToRegionType(det.ClassId);
            RegionShape shape = type is RegionType.Caption or RegionType.Sfx
                ? new RectShape(det.X1, det.Y1, det.X2 - det.X1, det.Y2 - det.Y1)
                : new EllipseShape(
                    (det.X1 + det.X2) * 0.5,
                    (det.Y1 + det.Y2) * 0.5,
                    (det.X2 - det.X1) * 0.5,
                    (det.Y2 - det.Y1) * 0.5);

            bubbles.Add(new DetectedBubble(shape, type, det.Confidence));
        }

        return bubbles;
    }

    private static (DenseTensor<float> Tensor, float Scale, float PadX, float PadY) PrepareLetterboxTensor(
        SKBitmap source,
        int targetSize)
    {
        var scale = MathF.Min((float)targetSize / source.Width, (float)targetSize / source.Height);
        var scaledW = source.Width * scale;
        var scaledH = source.Height * scale;
        var padX = (targetSize - scaledW) * 0.5f;
        var padY = (targetSize - scaledH) * 0.5f;

        var info = new SKImageInfo(targetSize, targetSize, SKColorType.Rgba8888, SKAlphaType.Premul);
        using var surface = SKSurface.Create(info);
        var canvas = surface.Canvas;
        canvas.Clear(new SKColor(114, 114, 114));

        using var image = SKImage.FromBitmap(source);
        var destRect = new SKRect(padX, padY, padX + scaledW, padY + scaledH);
        canvas.DrawImage(image, destRect, new SKSamplingOptions(SKFilterMode.Linear, SKMipmapMode.None));

        using var snapshot = surface.Snapshot();
        using var resized = SKBitmap.FromImage(snapshot);

        var tensor = new DenseTensor<float>([1, 3, targetSize, targetSize]);
        const float inv255 = 1f / 255f;

        for (var y = 0; y < targetSize; y++)
        {
            for (var x = 0; x < targetSize; x++)
            {
                var px = resized.GetPixel(x, y);
                tensor[0, 0, y, x] = px.Red * inv255;
                tensor[0, 1, y, x] = px.Green * inv255;
                tensor[0, 2, y, x] = px.Blue * inv255;
            }
        }

        return (tensor, scale, padX, padY);
    }

    private List<RawDetection> ParseYoloOutput(
        Tensor<float> output,
        int origWidth,
        int origHeight,
        float scale,
        float padX,
        float padY)
    {
        var dims = output.Dimensions;
        if (dims.Length < 3)
            return [];

        var d1 = dims[1];
        var d2 = dims[2];

        // YOLOv8/v11 outputs [1, 4 + numClasses, numAnchors] where d1 < d2.
        // YOLOv5/classic outputs [1, numAnchors, 5 + numClasses] where d1 > d2.
        var isChannelsFirst = d1 < d2 && d1 >= 5 && d1 <= 128;
        var numAnchors = isChannelsFirst ? d2 : d1;
        var stride = isChannelsFirst ? d1 : d2;

        if (stride < 5 || numAnchors <= 0)
            return [];

        var detections = new List<RawDetection>();

        for (var i = 0; i < numAnchors; i++)
        {
            float cx, cy, w, h;
            float bestScore;
            var bestClass = 0;

            if (isChannelsFirst)
            {
                cx = output[0, 0, i];
                cy = output[0, 1, i];
                w = output[0, 2, i];
                h = output[0, 3, i];

                bestScore = float.MinValue;
                for (var c = 4; c < stride; c++)
                {
                    var score = output[0, c, i];
                    if (score > bestScore)
                    {
                        bestScore = score;
                        bestClass = c - 4;
                    }
                }
            }
            else
            {
                cx = output[0, i, 0];
                cy = output[0, i, 1];
                w = output[0, i, 2];
                h = output[0, i, 3];

                var objConf = output[0, i, 4];
                if (stride == 5)
                {
                    bestScore = objConf;
                }
                else
                {
                    bestScore = float.MinValue;
                    for (var c = 5; c < stride; c++)
                    {
                        var score = objConf * output[0, i, c];
                        if (score > bestScore)
                        {
                            bestScore = score;
                            bestClass = c - 5;
                        }
                    }
                }
            }

            if (bestScore < _confidenceThreshold)
                continue;

            // Support models that emit normalized [0..1] coordinates as well as pixel [0..inputSize] coordinates.
            if (cx <= 1.5f && cy <= 1.5f && w <= 1.5f && h <= 1.5f)
            {
                cx *= _inputSize;
                cy *= _inputSize;
                w *= _inputSize;
                h *= _inputSize;
            }

            var x1 = Math.Clamp((cx - w * 0.5f - padX) / scale, 0f, origWidth);
            var y1 = Math.Clamp((cy - h * 0.5f - padY) / scale, 0f, origHeight);
            var x2 = Math.Clamp((cx + w * 0.5f - padX) / scale, 0f, origWidth);
            var y2 = Math.Clamp((cy + h * 0.5f - padY) / scale, 0f, origHeight);

            if (x2 - x1 < 4f || y2 - y1 < 4f)
                continue;

            detections.Add(new RawDetection(x1, y1, x2, y2, Math.Clamp(bestScore, 0f, 1f), bestClass));
        }

        return detections;
    }

    private static List<RawDetection> ApplyNms(List<RawDetection> detections, float iouThreshold)
    {
        detections.Sort((a, b) => b.Confidence.CompareTo(a.Confidence));
        var kept = new List<RawDetection>(detections.Count);

        foreach (var det in detections)
        {
            var suppressed = false;
            foreach (var existing in kept)
            {
                if (ComputeIoU(det, existing) > iouThreshold)
                {
                    suppressed = true;
                    break;
                }
            }

            if (!suppressed)
                kept.Add(det);
        }

        return kept;
    }

    private static float ComputeIoU(RawDetection a, RawDetection b)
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

    private static RegionType MapClassToRegionType(int classId) => classId switch
    {
        0 => RegionType.Speech,
        1 => RegionType.Thought,
        2 => RegionType.Shout,
        3 => RegionType.Caption,
        4 => RegionType.Sfx,
        _ => RegionType.Speech
    };

    /// <inheritdoc />
    public void Dispose()
    {
        if (_disposed)
            return;

        _session.Dispose();
        _disposed = true;
    }

    private readonly record struct RawDetection(float X1, float Y1, float X2, float Y2, float Confidence, int ClassId);
}
