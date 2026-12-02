using ComicISO.Format.Models;
using ComicISO.Import;
using ComicISO.Rendering;
using Microsoft.ML.OnnxRuntime;
using Microsoft.ML.OnnxRuntime.Tensors;
using SkiaSharp;

namespace ComicISO.AI;

/// <summary>
/// ONNX Runtime-backed inpainting provider targeting LaMa-style <c>.onnx</c> models
/// (512x512 RGB image tensor + 512x512 single-channel binary mask tensor).
/// Automatically falls back to <see cref="SmartFillBubbleCleaner"/> when no model path is supplied.
/// </summary>
public sealed class OnnxInpaintingProvider : IInpaintingProvider, IDisposable
{
    private readonly InferenceSession? _session;
    private readonly IInpaintingProvider _fallback;
    private readonly string? _imageInputName;
    private readonly string? _maskInputName;
    private readonly int _inputSize;
    private bool _disposed;

    /// <summary>
    /// Gets whether an ONNX inpainting model is currently loaded.
    /// </summary>
    public bool IsModelLoaded => _session is not null;

    /// <summary>
    /// Initializes a new <see cref="OnnxInpaintingProvider"/>.
    /// When <paramref name="modelPath"/> is null or whitespace, all calls delegate to <paramref name="fallbackProvider"/>
    /// (defaulting to <see cref="SmartFillBubbleCleaner"/>).
    /// </summary>
    /// <param name="modelPath">Optional path to a LaMa-compatible ONNX inpainting model.</param>
    /// <param name="fallbackProvider">Optional fallback cleaner used when no model is loaded or an override color is specified.</param>
    /// <param name="inputSize">Square resolution expected by the inpainting model (default 512).</param>
    /// <param name="sessionOptions">Optional ONNX Runtime session options.</param>
    public OnnxInpaintingProvider(
        string? modelPath = null,
        IInpaintingProvider? fallbackProvider = null,
        int inputSize = 512,
        SessionOptions? sessionOptions = null)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(inputSize, 64);

        _fallback = fallbackProvider ?? new SmartFillBubbleCleaner();
        _inputSize = inputSize;

        if (!string.IsNullOrWhiteSpace(modelPath))
        {
            if (!File.Exists(modelPath))
                throw new FileNotFoundException("ONNX inpainting model file was not found.", modelPath);

            _session = sessionOptions is null
                ? new InferenceSession(modelPath)
                : new InferenceSession(modelPath, sessionOptions);

            ResolveInputNames(_session, out _imageInputName, out _maskInputName);
        }
    }

    /// <inheritdoc />
    public byte[] CleanRegion(byte[] pageImageBytes, RegionShape shape, SKColor? overrideColor = null)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        ArgumentNullException.ThrowIfNull(pageImageBytes);
        ArgumentNullException.ThrowIfNull(shape);

        if (_session is null || _imageInputName is null || _maskInputName is null || overrideColor.HasValue)
            return _fallback.CleanRegion(pageImageBytes, shape, overrideColor);

        using var data = SKData.CreateCopy(pageImageBytes);
        using var decoded = SKBitmap.Decode(data)
            ?? throw new InvalidDataException("Could not decode comic page image.");

        var bounds = ShapeGeometry.GetBounds(shape);
        if (bounds.IsEmpty)
            return pageImageBytes;

        var imageTensor = PrepareImageTensor(decoded, _inputSize);
        var maskTensor = PrepareMaskTensor(decoded.Width, decoded.Height, shape, _inputSize);

        var inputs = new List<NamedOnnxValue>(2)
        {
            NamedOnnxValue.CreateFromTensor(_imageInputName, imageTensor),
            NamedOnnxValue.CreateFromTensor(_maskInputName, maskTensor)
        };

        using var results = _session.Run(inputs);
        var outputTensor = results.FirstOrDefault()?.AsTensor<float>();
        if (outputTensor is null)
            return _fallback.CleanRegion(pageImageBytes, shape, overrideColor);

        using var inpaintedBitmap = TensorToBitmap(outputTensor, _inputSize);
        return CompositeInpaintedRegion(decoded, inpaintedBitmap, shape);
    }

    private static void ResolveInputNames(
        InferenceSession session,
        out string imageInputName,
        out string maskInputName)
    {
        string? imgName = null;
        string? mskName = null;

        foreach (var (name, meta) in session.InputMetadata)
        {
            if (name.Contains("mask", StringComparison.OrdinalIgnoreCase))
            {
                mskName = name;
            }
            else if (name.Contains("image", StringComparison.OrdinalIgnoreCase))
            {
                imgName = name;
            }
            else if (meta.Dimensions.Length >= 2 && meta.Dimensions[1] == 1 && mskName is null)
            {
                mskName = name;
            }
            else if (imgName is null)
            {
                imgName = name;
            }
        }

        var keys = session.InputMetadata.Keys.ToArray();
        imageInputName = imgName ?? (keys.Length > 0 ? keys[0] : "image");
        maskInputName = mskName ?? (keys.Length > 1 ? keys[1] : "mask");
    }

    private static DenseTensor<float> PrepareImageTensor(SKBitmap source, int size)
    {
        var info = new SKImageInfo(size, size, SKColorType.Rgba8888, SKAlphaType.Premul);
        using var surface = SKSurface.Create(info);
        var canvas = surface.Canvas;
        canvas.Clear(SKColors.Black);

        using var image = SKImage.FromBitmap(source);
        canvas.DrawImage(image, new SKRect(0, 0, size, size), new SKSamplingOptions(SKFilterMode.Linear, SKMipmapMode.None));

        using var snapshot = surface.Snapshot();
        using var resized = SKBitmap.FromImage(snapshot);

        var tensor = new DenseTensor<float>([1, 3, size, size]);
        const float inv255 = 1f / 255f;

        for (var y = 0; y < size; y++)
        {
            for (var x = 0; x < size; x++)
            {
                var px = resized.GetPixel(x, y);
                tensor[0, 0, y, x] = px.Red * inv255;
                tensor[0, 1, y, x] = px.Green * inv255;
                tensor[0, 2, y, x] = px.Blue * inv255;
            }
        }

        return tensor;
    }

    private static DenseTensor<float> PrepareMaskTensor(int origWidth, int origHeight, RegionShape shape, int size)
    {
        var info = new SKImageInfo(size, size, SKColorType.Rgba8888, SKAlphaType.Premul);
        using var surface = SKSurface.Create(info);
        var canvas = surface.Canvas;
        canvas.Clear(SKColors.Black);

        canvas.Save();
        canvas.Scale((float)size / origWidth, (float)size / origHeight);
        using var path = ShapeGeometry.CreatePath(shape);
        using var paint = new SKPaint
        {
            Color = SKColors.White,
            Style = SKPaintStyle.Fill,
            IsAntialias = false
        };
        canvas.DrawPath(path, paint);
        canvas.Restore();

        using var snapshot = surface.Snapshot();
        using var maskBitmap = SKBitmap.FromImage(snapshot);

        var tensor = new DenseTensor<float>([1, 1, size, size]);
        for (var y = 0; y < size; y++)
        {
            for (var x = 0; x < size; x++)
            {
                var px = maskBitmap.GetPixel(x, y);
                tensor[0, 0, y, x] = px.Red >= 128 ? 1f : 0f;
            }
        }

        return tensor;
    }

    private static SKBitmap TensorToBitmap(Tensor<float> output, int fallbackSize)
    {
        var dims = output.Dimensions;
        var h = dims.Length >= 4 ? dims[2] : fallbackSize;
        var w = dims.Length >= 4 ? dims[3] : fallbackSize;

        // Detect whether model outputs [0..1] floats or [0..255] floats.
        var maxSample = 0f;
        var stepY = Math.Max(1, h / 16);
        var stepX = Math.Max(1, w / 16);
        for (var y = 0; y < h; y += stepY)
        {
            for (var x = 0; x < w; x += stepX)
            {
                var v = output[0, 0, y, x];
                if (v > maxSample) maxSample = v;
            }
        }

        var scale = maxSample <= 1.5f ? 255f : 1f;
        var bitmap = new SKBitmap(new SKImageInfo(w, h, SKColorType.Rgba8888, SKAlphaType.Premul));

        for (var y = 0; y < h; y++)
        {
            for (var x = 0; x < w; x++)
            {
                var r = (byte)Math.Clamp(MathF.Round(output[0, 0, y, x] * scale), 0f, 255f);
                var g = (byte)Math.Clamp(MathF.Round(output[0, 1, y, x] * scale), 0f, 255f);
                var b = (byte)Math.Clamp(MathF.Round(output[0, 2, y, x] * scale), 0f, 255f);
                bitmap.SetPixel(x, y, new SKColor(r, g, b, 255));
            }
        }

        return bitmap;
    }

    private static byte[] CompositeInpaintedRegion(SKBitmap original, SKBitmap inpainted, RegionShape shape)
    {
        var info = new SKImageInfo(original.Width, original.Height, SKColorType.Rgba8888, SKAlphaType.Premul);
        using var surface = SKSurface.Create(info);
        var canvas = surface.Canvas;

        using var baseImage = SKImage.FromBitmap(original);
        var fullRect = new SKRect(0, 0, original.Width, original.Height);
        canvas.DrawImage(baseImage, fullRect, SKSamplingOptions.Default);

        canvas.Save();
        using var clipPath = ShapeGeometry.CreatePath(shape);
        canvas.ClipPath(clipPath, SKClipOperation.Intersect, antialias: true);

        using var patchImage = SKImage.FromBitmap(inpainted);
        canvas.DrawImage(patchImage, fullRect, new SKSamplingOptions(SKFilterMode.Linear, SKMipmapMode.None));
        canvas.Restore();

        using var snapshot = surface.Snapshot();
        using var encoded = snapshot.Encode(SKEncodedImageFormat.Webp, 92);
        return encoded.ToArray();
    }

    /// <inheritdoc />
    public void Dispose()
    {
        if (_disposed)
            return;

        _session?.Dispose();
        _disposed = true;
    }
}
