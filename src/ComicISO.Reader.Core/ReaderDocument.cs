using System.Runtime.InteropServices;
using ComicISO.Import;
using ComicISO.Format;
using ComicISO.Format.Models;
using Docnet.Core;
using Docnet.Core.Models;
using SharpCompress.Archives;
using SkiaSharp;

namespace ComicISO.Reader.Core;

/// <summary>Opens supported reading formats entirely in memory, retaining archive image bytes.</summary>
public static class ReaderDocument
{
    public static ComicArchiveReader Open(string path)
    {
        using var source = File.OpenRead(path);
        return Open(source, Path.GetFileName(path));
    }

    public static ComicArchiveReader Open(Stream source, string fileName)
    {
        using var input = new MemoryStream();
        source.CopyTo(input);
        input.Position = 0;
        var extension = Path.GetExtension(fileName).ToLowerInvariant();
        if (extension == ".ciso")
        {
            var owned = new MemoryStream(input.ToArray(), writable: false);
            try { return ComicArchiveReader.Open(owned); }
            catch { owned.Dispose(); throw; }
        }
        if (extension is not (".cbz" or ".cbr" or ".pdf"))
            throw new NotSupportedException("Formati supportati: CISO, CBZ, CBR e PDF.");
        var package = new ComicPackage
        {
            Manifest = new ComicManifest
            {
                Metadata = new ComicMetadata { Title = Path.GetFileNameWithoutExtension(fileName), DefaultLanguage = "und" },
                Languages = [new LanguageEntry { Code = "und", Name = "Originale", File = "locales/und.xml" }]
            }
        };
        package.Locales["und"] = new ComicLocale { Language = "und" };
        void AddPage(byte[] bytes, string imageExtension, int width, int height)
        {
            var number = package.Manifest.Pages.Count + 1;
            var path = $"pages/{number:D5}{imageExtension}";
            package.Manifest.Pages.Add(new PageEntry { Id = $"p{number:D5}", File = path, Width = width, Height = height });
            package.Pages[path] = bytes;
        }
        if (extension == ".pdf")
        {
            using var pdf = DocLib.Instance.GetDocReader(input.ToArray(), new PageDimensions(2000, 4000));
            for (var index = 0; index < pdf.GetPageCount(); index++)
            {
                using var page = pdf.GetPageReader(index);
                var width = page.GetPageWidth(); var height = page.GetPageHeight();
                var pixels = page.GetImage();
                if (width <= 0 || height <= 0 || pixels.Length < checked(width * height * 4))
                    throw new InvalidDataException("Pagina PDF non leggibile.");
                using var bitmap = new SKBitmap(width, height, SKColorType.Bgra8888, SKAlphaType.Premul);
                Marshal.Copy(pixels, 0, bitmap.GetPixels(), checked(width * height * 4));
                using var image = SKImage.FromBitmap(bitmap);
                using var opaque = SKSurface.Create(new SKImageInfo(width, height, SKColorType.Bgra8888, SKAlphaType.Opaque));
                opaque.Canvas.Clear(SKColors.White);
                opaque.Canvas.DrawImage(image, 0, 0, new SKSamplingOptions(SKFilterMode.Linear));
                using var flattened = opaque.Snapshot();
                using var png = flattened.Encode(SKEncodedImageFormat.Png, 100);
                AddPage(png.ToArray(), ".png", width, height);
            }
        }
        else
        {
            using var archive = ArchiveFactory.OpenArchive(input);
            var entries = archive.Entries.Where(e => !e.IsDirectory && !string.IsNullOrWhiteSpace(e.Key) &&
                !e.Key.Contains("__MACOSX", StringComparison.OrdinalIgnoreCase) &&
                Path.GetExtension(e.Key).ToLowerInvariant() is ".png" or ".jpg" or ".jpeg" or ".webp" or ".bmp" or ".gif")
                .OrderBy(e => e.Key, NaturalSortComparer.Instance);
            foreach (var entry in entries)
            {
                using var stream = entry.OpenEntryStream();
                using var bytes = new MemoryStream(); stream.CopyTo(bytes);
                var original = bytes.ToArray();
                using var data = SKData.CreateCopy(original);
                using var image = SKImage.FromEncodedData(data);
                if (image is not null) AddPage(original, Path.GetExtension(entry.Key!).ToLowerInvariant(), image.Width, image.Height);
            }
        }
        if (package.Manifest.Pages.Count == 0) throw new InvalidDataException("Il documento non contiene pagine leggibili.");
        package.Manifest.Metadata.CoverPage = package.Manifest.Pages[0].Id;
        var memory = new MemoryStream();
        try
        {
            ComicArchiveWriter.Save(package, memory);
            memory.Position = 0;
            return ComicArchiveReader.Open(memory);
        }
        catch { memory.Dispose(); throw; }
    }

}
