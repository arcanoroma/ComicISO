using System.Reflection;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text.Json;

namespace ComicISO.UI;

/// <summary>Extracts the native libraries embedded in a NativeAOT executable into a versioned cache.</summary>
public static partial class NativeBundle
{
    private static readonly Dictionary<string, string> Libraries = new(StringComparer.OrdinalIgnoreCase);
    public static string? CacheDirectory { get; private set; }

    public static void Initialize()
    {
        var assembly = Assembly.GetEntryAssembly()!;
        using var manifest = assembly.GetManifestResourceStream("ComicISO.NativeBundle.manifest.json");
        if (manifest is null) return; // Normal developer builds and the initial AOT publish use sidecars.
        using var json = JsonDocument.Parse(manifest);
        var id = json.RootElement.GetProperty("id").GetString()!;
        if (id.Length != 64 || id.Any(c => !Uri.IsHexDigit(c))) throw new InvalidDataException("Invalid native bundle ID.");
        var parent = Environment.GetEnvironmentVariable("COMICISO_NATIVE_CACHE");
        if (string.IsNullOrWhiteSpace(parent))
            parent = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "ComicISO", "Native");
        var root = Path.GetFullPath(Path.Combine(parent, id));
        Directory.CreateDirectory(root);
        foreach (var entry in json.RootElement.GetProperty("files").EnumerateArray())
        {
            var relative = entry.GetProperty("path").GetString()!;
            var path = Path.GetFullPath(Path.Combine(root, relative));
            if (!path.StartsWith(root + Path.DirectorySeparatorChar, StringComparison.Ordinal))
                throw new InvalidDataException("Native bundle entry escapes the cache.");
            var digest = entry.GetProperty("sha256").GetString()!;
            bool Valid()
            {
                if (!File.Exists(path)) return false;
                using var file = File.OpenRead(path);
                return string.Equals(Convert.ToHexString(SHA256.HashData(file)), digest, StringComparison.OrdinalIgnoreCase);
            }
            if (!Valid())
            {
                Directory.CreateDirectory(Path.GetDirectoryName(path)!);
                var temporary = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
                try
                {
                    using (var resource = assembly.GetManifestResourceStream("ComicISO.NativeBundle/" + relative.Replace('\\', '/'))
                           ?? throw new InvalidDataException($"Missing bundled resource: {relative}"))
                    using (var output = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                        resource.CopyTo(output);
                    using (var written = File.OpenRead(temporary))
                        if (!string.Equals(Convert.ToHexString(SHA256.HashData(written)), digest, StringComparison.OrdinalIgnoreCase))
                            throw new InvalidDataException($"Native bundle checksum mismatch: {relative}");
                    try { File.Move(temporary, path, overwrite: true); }
                    catch (IOException) when (Valid()) { /* A concurrent instance extracted the same file. */ }
                }
                finally { if (File.Exists(temporary)) File.Delete(temporary); }
            }
            Libraries.TryAdd(Path.GetFileName(path), path);
        }
        CacheDirectory = root;
        AppContext.SetData("ComicISO.NativeDirectory", root);
        if (OperatingSystem.IsWindows() && !SetDllDirectory(root))
            throw new System.ComponentModel.Win32Exception(Marshal.GetLastPInvokeError());
        foreach (var loaded in AppDomain.CurrentDomain.GetAssemblies()) RegisterResolver(loaded);
        AppDomain.CurrentDomain.AssemblyLoad += (_, e) => RegisterResolver(e.LoadedAssembly);
    }

    public static string? FindLibrary(string name)
    {
        foreach (var candidate in new[] { name, name + ".dll", name + ".so", "lib" + name + ".so", name + ".dylib", "lib" + name + ".dylib" })
            if (Libraries.TryGetValue(candidate, out var path)) return path;
        return null;
    }

    private static void RegisterResolver(Assembly assembly)
    {
        try { NativeLibrary.SetDllImportResolver(assembly, (name, _, _) => FindLibrary(name) is { } path ? NativeLibrary.Load(path) : IntPtr.Zero); }
        catch (InvalidOperationException) { /* The dependency already owns its resolver. */ }
    }

    [LibraryImport("kernel32.dll", EntryPoint = "SetDllDirectoryW", SetLastError = true, StringMarshalling = StringMarshalling.Utf16)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool SetDllDirectory(string path);
}
