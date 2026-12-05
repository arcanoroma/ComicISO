using System.Runtime.InteropServices;
using SkiaSharp;

namespace ComicISO.AI;

/// <summary>Tesseract's stable C API, avoiding the managed wrapper's runtime code generation.</summary>
internal static unsafe class NativeTesseract
{
    private static IntPtr _module;
    private static IntPtr _leptonica;

    public static string Recognize(byte[] png, string dataPath, string language)
    {
        if (_module == IntPtr.Zero && !TryLoad()) return string.Empty;
        var create = (delegate* unmanaged[Cdecl]<IntPtr>)NativeLibrary.GetExport(_module, "TessBaseAPICreate");
        var init = (delegate* unmanaged[Cdecl]<IntPtr, byte*, byte*, int>)NativeLibrary.GetExport(_module, "TessBaseAPIInit3");
        var setImage = (delegate* unmanaged[Cdecl]<IntPtr, byte*, int, int, int, int, void>)NativeLibrary.GetExport(_module, "TessBaseAPISetImage");
        var setPageMode = (delegate* unmanaged[Cdecl]<IntPtr, int, void>)NativeLibrary.GetExport(_module, "TessBaseAPISetPageSegMode");
        var recognize = (delegate* unmanaged[Cdecl]<IntPtr, IntPtr, int>)NativeLibrary.GetExport(_module, "TessBaseAPIRecognize");
        var getText = (delegate* unmanaged[Cdecl]<IntPtr, IntPtr>)NativeLibrary.GetExport(_module, "TessBaseAPIGetUTF8Text");
        var deleteText = (delegate* unmanaged[Cdecl]<IntPtr, void>)NativeLibrary.GetExport(_module, "TessDeleteText");
        var delete = (delegate* unmanaged[Cdecl]<IntPtr, void>)NativeLibrary.GetExport(_module, "TessBaseAPIDelete");
        using var bitmap = SKBitmap.Decode(png) ?? throw new InvalidDataException("Invalid OCR crop.");
        var colors = bitmap.Pixels;
        var gray = new byte[colors.Length];
        for (var i = 0; i < colors.Length; i++) gray[i] = (byte)((colors[i].Red * 77 + colors[i].Green * 150 + colors[i].Blue * 29) >> 8);
        var engine = create();
        if (engine == IntPtr.Zero) return string.Empty;
        var data = Marshal.StringToCoTaskMemUTF8(dataPath);
        var lang = Marshal.StringToCoTaskMemUTF8(language);
        try
        {
            if (init(engine, (byte*)data, (byte*)lang) != 0) return string.Empty;
            setPageMode(engine, 3); // PSM_AUTO, matching the previous managed provider.
            fixed (byte* pixels = gray)
            {
                setImage(engine, pixels, bitmap.Width, bitmap.Height, 1, bitmap.Width);
                if (recognize(engine, IntPtr.Zero) != 0) return string.Empty;
                var text = getText(engine);
                try { return Marshal.PtrToStringUTF8(text) ?? string.Empty; }
                finally { if (text != IntPtr.Zero) deleteText(text); }
            }
        }
        finally { Marshal.FreeCoTaskMem(data); Marshal.FreeCoTaskMem(lang); delete(engine); }
    }

    private static bool TryLoad()
    {
        var directories = new[] { AppContext.GetData("ComicISO.NativeDirectory") as string, AppContext.BaseDirectory };
        foreach (var directory in directories)
        {
            if (directory is null) continue;
            foreach (var subdirectory in new[] { directory, Path.Combine(directory, "x64") })
            {
                var lept = Path.Combine(subdirectory, "leptonica-1.82.0.dll");
                if (OperatingSystem.IsWindows() && File.Exists(lept) && _leptonica == IntPtr.Zero) NativeLibrary.TryLoad(lept, out _leptonica);
                foreach (var name in OperatingSystem.IsWindows() ? new[] { "tesseract50.dll" } : OperatingSystem.IsMacOS() ? new[] { "libtesseract.dylib" } : new[] { "libtesseract.so.5", "libtesseract.so" })
                    if (File.Exists(Path.Combine(subdirectory, name)) && NativeLibrary.TryLoad(Path.Combine(subdirectory, name), out _module)) return true;
            }
        }
        foreach (var name in OperatingSystem.IsWindows() ? new[] { "tesseract50.dll" } : OperatingSystem.IsMacOS() ? new[] { "/opt/homebrew/lib/libtesseract.dylib", "/usr/local/lib/libtesseract.dylib", "libtesseract.dylib" } : new[] { "libtesseract.so.5", "libtesseract.so" })
            if (NativeLibrary.TryLoad(name, out _module)) return true;
        return false;
    }
}
