using Avalonia.Controls;
using Avalonia.Media;

namespace ComicISO.Editor;

/// <summary>
/// Clean SVG vector icons for Photoshop-style square toolbar buttons.
/// </summary>
public static class EditorIcons
{
    public static PathIcon Create(string pathData, double size = 18) => new()
    {
        Data = StreamGeometry.Parse(pathData),
        Width = size,
        Height = size
    };

    // Magic Wand (wand + sparkles)
    public const string MagicWand =
        "M3,21 L14,10 L16,12 L5,23 Z M15,3 L16,6 L19,7 L16,8 L15,11 L14,8 L11,7 L14,6 Z M20,11 L20.7,13 L22.7,13.7 L20.7,14.4 L20,16.4 L19.3,14.4 L17.3,13.7 L19.3,13 Z";

    // Pen Tool (Bezier fountain pen nib)
    public const string PenTool =
        "M12,2 L19,11 L16,18 L8,18 L5,11 Z M12,2 L12,11 M9,20 L15,20 L15,22 L9,22 Z";

    // Select Arrow (cursor pointer)
    public const string SelectArrow =
        "M5,3 L19,12 L12,13.5 L15,20.5 L12.5,21.5 L9.5,14.5 L5,18 Z";

    // Auto-Detect & Clean (document + scan sparkles)
    public const string AutoDetect =
        "M4,4 L9,4 L9,6 L6,6 L6,9 L4,9 Z M15,4 L20,4 L20,9 L18,9 L18,6 L15,6 Z M4,15 L6,15 L6,18 L9,18 L9,20 L4,20 Z M18,15 L20,15 L20,20 L15,20 L15,18 L18,18 Z M12,7 L13.4,10.6 L17,12 L13.4,13.4 L12,17 L10.6,13.4 L7,12 L10.6,10.6 Z";

    // Toggle Dynamic Text ("T")
    public const string ToggleText =
        "M4,5 L20,5 L20,8 L13.5,8 L13.5,20 L10.5,20 L10.5,8 L4,8 Z";

    // Toggle Contour Borders (dashed square)
    public const string ToggleBorders =
        "M3,3 L8,3 L8,5 L5,5 L5,8 L3,8 Z M10,3 L14,3 L14,5 L10,5 Z M16,3 L21,3 L21,8 L19,8 L19,5 L16,5 Z M3,10 L5,10 L5,14 L3,14 Z M19,10 L21,10 L21,14 L19,14 Z M3,16 L5,16 L5,19 L8,19 L8,21 L3,21 Z M10,19 L14,19 L14,21 L10,21 Z M19,16 L21,16 L21,21 L16,21 L16,19 L19,19 Z";
}
