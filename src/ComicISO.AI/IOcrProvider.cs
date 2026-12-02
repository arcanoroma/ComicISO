using System.Text;
using ComicISO.Format.Models;
using ComicISO.Rendering;
using Microsoft.ML.OnnxRuntime;
using Microsoft.ML.OnnxRuntime.Tensors;
using SkiaSharp;

namespace ComicISO.AI;

/// <summary>
/// Abstraction for recognizing dialogue or caption text inside a detected comic region.
/// </summary>
public interface IOcrProvider
{
    /// <summary>
    /// Extracts text from the specified region of a comic page image.
    /// </summary>
    /// <param name="pageImageBytes">Encoded comic page image bytes.</param>
    /// <param name="region">Region shape defining the crop area in page coordinates.</param>
    /// <param name="languageHint">Optional BCP-47 language hint (e.g., "en", "ja", "it").</param>
    /// <returns>Recognized text, or an empty string if no text was recognized.</returns>
    string RecognizeText(byte[] pageImageBytes, RegionShape region, string? languageHint = null);
}

/// <summary>
/// ONNX Runtime-backed OCR text recognition provider with graceful empty fallback when no model is loaded.
/// Supports CTC-style sequence recognition models taking <c>[1, C, H, W]</c> normalized tensors.
/// </summary>
public sealed class OnnxOcrProvider : IOcrProvider, IDisposable
{
    private static readonly string[] DefaultAsciiVocabulary = BuildDefaultAsciiVocabulary();

    private readonly InferenceSession? _session;
    private readonly string? _inputName;
    private readonly int _inputChannels;
    private readonly int _inputWidth;
    private readonly int _inputHeight;
    private readonly IReadOnlyList<string> _vocabulary;
    private bool _disposed;

    /// <summary>
    /// Gets whether an ONNX OCR model is currently loaded.
    /// </summary>
    public bool IsModelLoaded => _session is not null;

    /// <summary>
    /// Initializes a new <see cref="OnnxOcrProvider"/>.
    /// When <paramref name="modelPath"/> is null or empty, the provider operates in graceful fallback mode
    /// and returns <see cref="string.Empty"/> for all regions.
    /// </summary>
    /// <param name="modelPath">Optional path to an ONNX OCR recognition model.</param>
    /// <param name="vocabulary">Optional token vocabulary indexed from 0 (index 0 treated as CTC blank).</param>
    /// <param name="inputWidth">Target crop width for the model input.</param>
    /// <param name="inputHeight">Target crop height for the model input.</param>
    /// <param name="sessionOptions">Optional ONNX Runtime session options.</param>
    public OnnxOcrProvider(
        string? modelPath = null,
        IReadOnlyList<string>? vocabulary = null,
        int inputWidth = 384,
        int inputHeight = 64,
        SessionOptions? sessionOptions = null)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(inputWidth, 8);
        ArgumentOutOfRangeException.ThrowIfLessThan(inputHeight, 8);

        _inputWidth = inputWidth;
        _inputHeight = inputHeight;
        _vocabulary = vocabulary is { Count: > 0 } ? vocabulary : DefaultAsciiVocabulary;

        if (!string.IsNullOrWhiteSpace(modelPath))
        {
            if (!File.Exists(modelPath))
                throw new FileNotFoundException("ONNX OCR model file was not found.", modelPath);

            _session = sessionOptions is null
                ? new InferenceSession(modelPath)
                : new InferenceSession(modelPath, sessionOptions);

            var firstInput = _session.InputMetadata.First();
            _inputName = firstInput.Key;
            var dims = firstInput.Value.Dimensions;
            _inputChannels = dims.Length >= 2 && dims[1] == 1 ? 1 : 3;
        }
        else
        {
            _inputChannels = 3;
        }
    }

    /// <inheritdoc />
    public string RecognizeText(byte[] pageImageBytes, RegionShape region, string? languageHint = null)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        ArgumentNullException.ThrowIfNull(pageImageBytes);
        ArgumentNullException.ThrowIfNull(region);

        if (_session is null || _inputName is null || pageImageBytes.Length == 0)
            return string.Empty;

        using var data = SKData.CreateCopy(pageImageBytes);
        using var decoded = SKBitmap.Decode(data);
        if (decoded is null || decoded.Width <= 0 || decoded.Height <= 0)
            return string.Empty;

        var bounds = ShapeGeometry.GetBounds(region);
        var srcRect = new SKRect(
            Math.Clamp(bounds.Left, 0, decoded.Width),
            Math.Clamp(bounds.Top, 0, decoded.Height),
            Math.Clamp(bounds.Right, 0, decoded.Width),
            Math.Clamp(bounds.Bottom, 0, decoded.Height));

        if (srcRect.Width < 2f || srcRect.Height < 2f)
            return string.Empty;

        var tensor = PrepareCropTensor(decoded, srcRect);
        var inputs = new List<NamedOnnxValue>(1)
        {
            NamedOnnxValue.CreateFromTensor(_inputName, tensor)
        };

        using var results = _session.Run(inputs);
        var firstResult = results.FirstOrDefault();
        if (firstResult is null)
            return string.Empty;

        return DecodeOutput(firstResult);
    }

    private DenseTensor<float> PrepareCropTensor(SKBitmap source, SKRect srcRect)
    {
        var info = new SKImageInfo(_inputWidth, _inputHeight, SKColorType.Rgba8888, SKAlphaType.Premul);
        using var surface = SKSurface.Create(info);
        var canvas = surface.Canvas;
        canvas.Clear(SKColors.White);

        using var image = SKImage.FromBitmap(source);
        var destRect = new SKRect(0, 0, _inputWidth, _inputHeight);
        canvas.DrawImage(image, srcRect, destRect, new SKSamplingOptions(SKFilterMode.Linear, SKMipmapMode.None));

        using var snapshot = surface.Snapshot();
        using var crop = SKBitmap.FromImage(snapshot);

        var tensor = new DenseTensor<float>([1, _inputChannels, _inputHeight, _inputWidth]);
        const float inv255 = 1f / 255f;

        for (var y = 0; y < _inputHeight; y++)
        {
            for (var x = 0; x < _inputWidth; x++)
            {
                var px = crop.GetPixel(x, y);
                if (_inputChannels == 1)
                {
                    var lum = (0.299f * px.Red + 0.587f * px.Green + 0.114f * px.Blue) * inv255;
                    tensor[0, 0, y, x] = (lum - 0.5f) * 2f;
                }
                else
                {
                    tensor[0, 0, y, x] = (px.Red * inv255 - 0.5f) * 2f;
                    tensor[0, 1, y, x] = (px.Green * inv255 - 0.5f) * 2f;
                    tensor[0, 2, y, x] = (px.Blue * inv255 - 0.5f) * 2f;
                }
            }
        }

        return tensor;
    }

    private string DecodeOutput(DisposableNamedOnnxValue outputValue)
    {
        // Handle float logits [1, T, V] or [T, 1, V] via greedy CTC decoding.
        if (outputValue.ElementType == TensorElementType.Float)
        {
            var logits = outputValue.AsTensor<float>();
            var dims = logits.Dimensions;
            if (dims.Length != 3)
                return string.Empty;

            var batchFirst = dims[0] == 1;
            var timeSteps = batchFirst ? dims[1] : dims[0];
            var vocabSize = dims[2];

            var sb = new StringBuilder();
            var prevToken = 0;

            for (var t = 0; t < timeSteps; t++)
            {
                var bestIdx = 0;
                var bestVal = float.MinValue;
                for (var v = 0; v < vocabSize; v++)
                {
                    var val = batchFirst ? logits[0, t, v] : logits[t, 0, v];
                    if (val > bestVal)
                    {
                        bestVal = val;
                        bestIdx = v;
                    }
                }

                if (bestIdx != 0 && bestIdx != prevToken && bestIdx < _vocabulary.Count)
                    sb.Append(_vocabulary[bestIdx]);

                prevToken = bestIdx;
            }

            return sb.ToString().Trim();
        }

        // Handle integer token ID sequences [1, T].
        if (outputValue.ElementType == TensorElementType.Int64)
        {
            var ids = outputValue.AsTensor<long>();
            var sb = new StringBuilder();
            foreach (var rawId in ids)
            {
                var idx = (int)rawId;
                if (idx > 0 && idx < _vocabulary.Count)
                    sb.Append(_vocabulary[idx]);
            }

            return sb.ToString().Trim();
        }

        return string.Empty;
    }

    private static string[] BuildDefaultAsciiVocabulary()
    {
        var vocab = new List<string>(96) { string.Empty }; // index 0 = CTC blank
        for (var ch = 32; ch <= 126; ch++)
            vocab.Add(((char)ch).ToString());
        return vocab.ToArray();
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
