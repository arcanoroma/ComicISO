using System.IO.Compression;
using ComicISO.Reader.Core;
using SkiaSharp;

namespace ComicISO.Tests;

public sealed class ReaderFormatTests
{
    [Fact]
    public void ReaderChecksOpenCbzRealRarAndPdfWithoutTemporaryImageFiles() => ReaderReleaseChecks.Run();

    [Fact]
    public void CbzPagesAreNaturallySortedAndOriginalImageBytesAreRetained()
    {
        static byte[] Png(int width)
        {
            using var bitmap = new SKBitmap(width, 20); bitmap.Erase(SKColors.White);
            using var image = SKImage.FromBitmap(bitmap); using var bytes = image.Encode(SKEncodedImageFormat.Png, 100);
            return bytes.ToArray();
        }
        var originals = new[] { Png(10), Png(20), Png(30) };
        using var source = new MemoryStream();
        using (var zip = new ZipArchive(source, ZipArchiveMode.Create, true))
            foreach (var (name, index) in new[] { ("10.png", 2), ("2.png", 1), ("1.png", 0), ("__MACOSX/extra.png", 0) })
            { using var output = zip.CreateEntry(name).Open(); output.Write(originals[index]); }
        var originalArchive = source.ToArray(); source.Position = 0;
        using var reader = ReaderDocument.Open(source, "sample.CBZ");
        Assert.Equal(3, reader.Manifest.Pages.Count);
        Assert.Equal(new[] { 10, 20, 30 }, reader.Manifest.Pages.Select(p => p.Width));
        for (var index = 0; index < 3; index++) Assert.Equal(originals[index], reader.ReadPageBytes(reader.Manifest.Pages[index].Id));
        Assert.Equal(originalArchive, source.ToArray());
    }

    [Fact]
    public void EmptyAndUnsupportedDocumentsGiveAnError()
    {
        using var source = new MemoryStream();
        using (new ZipArchive(source, ZipArchiveMode.Create, true)) { }
        source.Position = 0;
        Assert.Throws<InvalidDataException>(() => ReaderDocument.Open(source, "empty.cbz"));
        source.Position = 0;
        Assert.Throws<NotSupportedException>(() => ReaderDocument.Open(source, "unsupported.xyz"));
    }
}
