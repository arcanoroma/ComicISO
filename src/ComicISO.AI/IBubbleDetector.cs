using ComicISO.Format.Models;

namespace ComicISO.AI;

/// <summary>
/// Represents a speech bubble or text region detected on a comic page.
/// </summary>
/// <param name="Shape">Geometry of the detected region in original page pixel coordinates.</param>
/// <param name="SuggestedType">Suggested semantic region type (speech, caption, shout, etc.).</param>
/// <param name="Confidence">Detection confidence score in the range [0, 1].</param>
public sealed record DetectedBubble(RegionShape Shape, RegionType SuggestedType, float Confidence);

/// <summary>
/// Abstraction for detecting speech bubbles and text regions on a comic page image.
/// </summary>
public interface IBubbleDetector
{
    /// <summary>
    /// Analyzes the encoded comic page image and returns all detected bubbles/regions.
    /// </summary>
    /// <param name="pageImageBytes">Encoded image bytes (PNG, JPEG, WebP, etc.).</param>
    /// <returns>Detected bubbles ordered for comic reading flow.</returns>
    IReadOnlyList<DetectedBubble> DetectBubbles(byte[] pageImageBytes);
}
