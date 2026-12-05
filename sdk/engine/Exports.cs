using System.Buffers.Binary;
using System.Collections.Concurrent;
using System.IO.Compression;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using ComicISO.Format;
using ComicISO.Format.Models;
using ComicISO.Rendering;
using SkiaSharp;

namespace ComicISO.NativeEngine;

public static unsafe class Exports
{
    private sealed class Session(ComicArchiveReader reader) : IDisposable
    {
        public readonly object Gate = new();
        public readonly ComicArchiveReader Reader = reader;
        public bool Closed;
        public void Dispose() { Closed = true; Reader.Dispose(); }
    }
    private sealed class ApiException(int status, string message) : Exception(message) { public int Status => status; }
    private static readonly ConcurrentDictionary<ulong, Session> Sessions = new();
    private static long _nextHandle;
    private const int InvalidArgument = -1, InvalidHandle = -2, InvalidArchive = -3;

    [UnmanagedCallersOnly(EntryPoint = "ciso_engine_open", CallConvs = [typeof(CallConvCdecl)])]
    public static int Open(byte* path, ulong* handle, byte* error)
    {
        ClearError(error);
        if (handle != null) *handle = 0;
        try
        {
            if (path == null || handle == null) throw new ApiException(InvalidArgument, "Path and handle output are required.");
            var filePath = ReadUtf8(path);
            if (string.IsNullOrWhiteSpace(filePath)) throw new ApiException(InvalidArgument, "Path is empty.");
            var stream = File.OpenRead(filePath);
            ComicArchiveReader? reader = null;
            try
            {
                ValidateContainer(stream);
                stream.Position = 0;
                reader = ComicArchiveReader.Open(stream);
                ValidateManifest(reader);
                var id = checked((ulong)Interlocked.Increment(ref _nextHandle));
                if (!Sessions.TryAdd(id, new Session(reader))) throw new InvalidOperationException("Handle allocation failed.");
                *handle = id;
            }
            catch { if (reader is not null) reader.Dispose(); else stream.Dispose(); throw; }
            return 0;
        }
        catch (Exception e) { return Fail(e, error); }
    }

    [UnmanagedCallersOnly(EntryPoint = "ciso_engine_read", CallConvs = [typeof(CallConvCdecl)])]
    public static int Read(ulong handle, byte* buffer, ulong capacity, ulong* required, byte* error)
    {
        ClearError(error);
        if (required != null) *required = 0;
        try
        {
            CheckOutput(buffer, capacity, required);
            var session = Find(handle);
            lock (session.Gate)
            {
                CheckOpen(session);
                var m = session.Reader.Manifest;
                using var ms = new MemoryStream();
                using (var json = new Utf8JsonWriter(ms))
                {
                    json.WriteStartObject();
                    json.WriteNumber("apiVersion", 1); json.WriteString("formatVersion", m.Version);
                    json.WriteString("title", m.Metadata.Title); json.WriteString("defaultLanguage", m.Metadata.DefaultLanguage);
                    json.WriteString("readingDirection", m.Metadata.ReadingDirection == ReadingDirection.Rtl ? "rtl" : "ltr");
                    json.WriteNumber("pageCount", m.Pages.Count);
                    json.WriteStartArray("pages");
                    for (var i = 0; i < m.Pages.Count; i++)
                    {
                        var p = m.Pages[i]; json.WriteStartObject(); json.WriteNumber("number", i + 1);
                        json.WriteString("id", p.Id); json.WriteNumber("width", p.Width); json.WriteNumber("height", p.Height);
                        json.WriteBoolean("spread", p.Spread); json.WriteEndObject();
                    }
                    json.WriteEndArray(); json.WriteStartArray("languages");
                    foreach (var l in m.Languages)
                    { json.WriteStartObject(); json.WriteString("code", l.Code); json.WriteString("name", l.Name); json.WriteEndObject(); }
                    json.WriteEndArray(); json.WriteEndObject();
                }
                var bytes = ms.ToArray();
                *required = (ulong)bytes.Length + 1;
                if (buffer == null || capacity < *required) return 1;
                bytes.CopyTo(new Span<byte>(buffer, bytes.Length)); buffer[bytes.Length] = 0;
                return 0;
            }
        }
        catch (Exception e) { return Fail(e, error); }
    }

    [UnmanagedCallersOnly(EntryPoint = "ciso_engine_render", CallConvs = [typeof(CallConvCdecl)])]
    public static int Render(ulong handle, uint pageNumber, byte* language, uint width, uint height, byte* buffer, ulong capacity, ulong* required, byte* error)
    {
        ClearError(error);
        if (required != null) *required = 0;
        try
        {
            CheckOutput(buffer, capacity, required);
            var session = Find(handle);
            lock (session.Gate)
            {
                CheckOpen(session);
                var reader = session.Reader;
                if (pageNumber == 0 || pageNumber > reader.Manifest.Pages.Count) throw new ApiException(-5, "Page numbers start at 1 and must be within pageCount.");
                var lang = language == null ? reader.Manifest.Metadata.DefaultLanguage : ReadUtf8(language);
                if (string.IsNullOrWhiteSpace(lang)) lang = reader.Manifest.Metadata.DefaultLanguage;
                var entry = reader.Manifest.Languages.FirstOrDefault(l => string.Equals(l.Code, lang, StringComparison.OrdinalIgnoreCase));
                if (entry is null) throw new ApiException(-6, "Language is not listed in the manifest.");
                var page = reader.Manifest.Pages[(int)pageNumber - 1];
                var (w, h) = Dimensions(page, width, height);
                var stride = checked((w * 3 + 3) & ~3);
                var size = checked(54 + stride * h);
                *required = (ulong)size;
                if (buffer == null || capacity < *required) return 1;
                using var artwork = SKImage.FromEncodedData(reader.ReadPageBytes(page.Id)) ?? throw new ApiException(-7, "Artwork codec could not decode the page.");
                // Refuse oversized source images before allocating a render surface.
                if ((long)artwork.Width * artwork.Height > 100_000_000) throw new ApiException(-7, "Source image exceeds the SDK pixel limit.");
                using var bitmap = new SKBitmap(w, h, SKColorType.Bgra8888, SKAlphaType.Opaque);
                if (bitmap.GetPixels() == IntPtr.Zero) throw new ApiException(-7, "Cannot allocate render surface.");
                using var canvas = new SKCanvas(bitmap);
                canvas.Clear(SKColors.White);
                var scale = Math.Min((double)w / page.Width, (double)h / page.Height);
                var rw = (float)(page.Width * scale); var rh = (float)(page.Height * scale);
                canvas.Translate((w - rw) / 2, (h - rh) / 2);
                var layout = reader.Layout.Pages.FirstOrDefault(p => string.Equals(p.PageId, page.Id, StringComparison.OrdinalIgnoreCase));
                ComicLocale? locale;
                try { locale = reader.ReadLocale(entry.Code); } catch (FileNotFoundException) { locale = null; }
                using var fonts = ComicFontCache.FromReader(reader);
                // Renderer clears its canvas, so isolate the page from letterboxing.
                using var pageSurface = new SKBitmap(Math.Max(1, (int)Math.Round(rw)), Math.Max(1, (int)Math.Round(rh)), SKColorType.Bgra8888, SKAlphaType.Premul);
                using (var pc = new SKCanvas(pageSurface))
                    new ComicPageRenderer().RenderPage(pc, new SKSize(pageSurface.Width, pageSurface.Height), artwork, page, layout, reader.Layout, locale, fonts);
                canvas.DrawBitmap(pageSurface, 0, 0, new SKSamplingOptions(SKFilterMode.Linear));
                canvas.Flush();
                var output = new Span<byte>(buffer, size); output.Clear();
                output[0] = (byte)'B'; output[1] = (byte)'M';
                BinaryPrimitives.WriteUInt32LittleEndian(output[2..], (uint)size);
                BinaryPrimitives.WriteUInt32LittleEndian(output[10..], 54);
                BinaryPrimitives.WriteUInt32LittleEndian(output[14..], 40);
                BinaryPrimitives.WriteInt32LittleEndian(output[18..], w);
                BinaryPrimitives.WriteInt32LittleEndian(output[22..], h);
                BinaryPrimitives.WriteUInt16LittleEndian(output[26..], 1);
                BinaryPrimitives.WriteUInt16LittleEndian(output[28..], 24);
                BinaryPrimitives.WriteUInt32LittleEndian(output[34..], (uint)(stride * h));
                var pixels = (byte*)bitmap.GetPixels();
                for (var y = 0; y < h; y++)
                {
                    var src = pixels + y * bitmap.RowBytes;
                    var dest = buffer + 54 + (h - 1 - y) * stride;
                    for (var x = 0; x < w; x++) { dest[x*3] = src[x*4]; dest[x*3+1] = src[x*4+1]; dest[x*3+2] = src[x*4+2]; }
                }
                return 0;
            }
        }
        catch (Exception e) { return Fail(e, error); }
    }

    [UnmanagedCallersOnly(EntryPoint = "ciso_engine_close", CallConvs = [typeof(CallConvCdecl)])]
    public static int Close(ulong handle, byte* error)
    {
        ClearError(error);
        try
        {
            if (!Sessions.TryRemove(handle, out var session)) throw new ApiException(InvalidHandle, "Invalid or closed handle.");
            lock (session.Gate) session.Dispose();
            return 0;
        }
        catch (Exception e) { return Fail(e, error); }
    }

    private static Session Find(ulong id) => Sessions.TryGetValue(id, out var session) ? session : throw new ApiException(InvalidHandle, "Invalid or closed handle.");
    private static void CheckOpen(Session s) { if (s.Closed) throw new ApiException(InvalidHandle, "Handle has been closed."); }
    private static void CheckOutput(byte* b, ulong c, ulong* n)
    { if (n == null || (b == null && c != 0)) throw new ApiException(InvalidArgument, "Required-size output is mandatory; NULL buffers require zero capacity."); }
    private static string ReadUtf8(byte* p)
    {
        var length = 0;
        while (length < 32768 && p[length] != 0) length++;
        if (length == 32768) throw new ApiException(InvalidArgument, "UTF-8 input exceeds 32767 bytes.");
        return new UTF8Encoding(false, true).GetString(new ReadOnlySpan<byte>(p, length));
    }
    private static (int, int) Dimensions(PageEntry page, uint width, uint height)
    {
        double w = width, h = height;
        if (w == 0 && h == 0) { w = page.Width; h = page.Height; }
        else if (w == 0) w = Math.Max(1, Math.Round(h * page.Width / page.Height));
        else if (h == 0) h = Math.Max(1, Math.Round(w * page.Height / page.Width));
        if (w < 1 || h < 1 || w > 16384 || h > 16384 || w * h > 100_000_000)
            throw new ApiException(InvalidArgument, "Resolution must be 1..16384 per side, up to 100 million pixels.");
        return ((int)w, (int)h);
    }
    private static void ValidateContainer(Stream stream)
    {
        using var zip = new ZipArchive(stream, ZipArchiveMode.Read, true);
        if (zip.Entries.Count > 65536) throw new ApiException(InvalidArchive, "Too many ZIP entries.");
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        long total = 0;
        foreach (var e in zip.Entries)
        {
            var name = e.FullName.Replace('\\', '/');
            if (name.StartsWith('/') || name.Contains(':') || name.Split('/').Any(p => p == "..") || !names.Add(name))
                throw new ApiException(InvalidArchive, "Unsafe or duplicate ZIP entry name.");
            if (e.Length > 256L * 1024 * 1024 || (name.EndsWith(".xml", StringComparison.OrdinalIgnoreCase) && e.Length > 16L * 1024 * 1024))
                throw new ApiException(InvalidArchive, "ZIP entry exceeds SDK size limit.");
            total = checked(total + e.Length);
            if (total > 8L * 1024 * 1024 * 1024) throw new ApiException(InvalidArchive, "Archive exceeds SDK expanded size limit.");
        }
    }
    private static void ValidateManifest(ComicArchiveReader r)
    {
        if (r.Manifest.Version != "1.0" || r.Layout.Version != "1.0") throw new ApiException(InvalidArchive, "Unsupported format version.");
        if (r.Manifest.Pages.Count == 0) throw new ApiException(InvalidArchive, "Archive has no pages.");
        if (r.Manifest.Pages.Any(p => string.IsNullOrWhiteSpace(p.Id) || p.Width <= 0 || p.Height <= 0))
            throw new ApiException(InvalidArchive, "Pages must have IDs and positive logical dimensions.");
        if (r.Manifest.Pages.Select(p => p.Id).Distinct(StringComparer.OrdinalIgnoreCase).Count() != r.Manifest.Pages.Count)
            throw new ApiException(InvalidArchive, "Duplicate page IDs.");
        if (r.Manifest.Languages.Count == 0 || r.Manifest.Languages.Any(l => string.IsNullOrWhiteSpace(l.Code)) ||
            r.Manifest.Languages.Select(l => l.Code).Distinct(StringComparer.OrdinalIgnoreCase).Count() != r.Manifest.Languages.Count ||
            !r.Manifest.Languages.Any(l => string.Equals(l.Code, r.Manifest.Metadata.DefaultLanguage, StringComparison.OrdinalIgnoreCase)))
            throw new ApiException(InvalidArchive, "Languages must be unique and include defaultLanguage.");
    }
    private static void ClearError(byte* e) { if (e != null) new Span<byte>(e, 512).Clear(); }
    private static int Fail(Exception ex, byte* error)
    {
        if (error != null)
        {
            var encoder = Encoding.UTF8.GetEncoder();
            encoder.Convert(ex.GetBaseException().Message.AsSpan(), new Span<byte>(error, 511), true, out _, out var used, out _);
            error[used] = 0;
        }
        return ex switch
        {
            ApiException api => api.Status,
            InvalidDataException or System.Xml.XmlException => InvalidArchive,
            IOException or UnauthorizedAccessException => -4,
            ArgumentException or OverflowException => InvalidArgument,
            _ => -8
        };
    }
}
