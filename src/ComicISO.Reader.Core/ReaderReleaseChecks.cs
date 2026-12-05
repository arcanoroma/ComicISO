using System.IO.Compression;
using ComicISO.Format;
using ComicISO.Rendering;
using SkiaSharp;

namespace ComicISO.Reader.Core;

public static class ReaderReleaseChecks
{
    public static void Run()
    {
        using var bitmap = new SKBitmap(32, 48);
        bitmap.Erase(SKColors.CornflowerBlue);
        using var image = SKImage.FromBitmap(bitmap);
        using var png = image.Encode(SKEncodedImageFormat.Png, 100);
        var original = png.ToArray();
        using var zip = new MemoryStream();
        using (var archive = new ZipArchive(zip, ZipArchiveMode.Create, true))
            foreach (var name in new[] { "1.png", "10.png", "2.png" })
            { using var output = archive.CreateEntry(name).Open(); output.Write(original); }
        zip.Position = 0;
        using (var comic = ReaderDocument.Open(zip, "test.cbz"))
        {
            CheckPages(comic, 3);
            if (!comic.ReadPageBytes(comic.Manifest.Pages[0].Id).AsSpan().SequenceEqual(original))
                throw new InvalidDataException("CBZ artwork bytes changed.");
        }
        using var rar = typeof(ReaderReleaseChecks).Assembly.GetManifestResourceStream("ComicISO.Reader.Core.Assets.smoke.cbr")
            ?? throw new InvalidDataException("Missing synthetic CBR fixture.");
        using (var comic = ReaderDocument.Open(rar, "test.cbr")) CheckPages(comic, 2);
        using var pdf = new MemoryStream();
        using (var document = SKDocument.CreatePdf(pdf))
        {
            document.BeginPage(80, 120).Clear(SKColors.White); document.EndPage();
            document.BeginPage(120, 80).Clear(SKColors.LightBlue); document.EndPage();
            document.Close();
        }
        pdf.Position = 0;
        using (var comic = ReaderDocument.Open(pdf, "test.pdf")) CheckPages(comic, 2);
        Console.WriteLine("Reader format checks passed: CBZ, real RAR/CBR, PDF and unchanged archive images.");
    }

    private static void CheckPages(ComicArchiveReader reader, int count)
    {
        if (reader.Manifest.Pages.Count != count) throw new InvalidDataException("Incorrect page count.");
        foreach (var page in reader.Manifest.Pages)
        {
            using var rendered = new ComicPageRenderer().RenderPageToBitmap(reader, page.Id, reader.Manifest.Metadata.DefaultLanguage, 96);
            if (rendered.Width != 96 || rendered.Height <= 0) throw new InvalidDataException("Page rendering failed.");
        }
    }
}
