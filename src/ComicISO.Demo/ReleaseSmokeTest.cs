using ComicISO.Format;
using ComicISO.Rendering;

namespace ComicISO.Demo;

/// <summary>Verifies published assets and native rendering without opening a window.</summary>
public static class ReleaseSmokeTest
{
    public static int Run(Action<ComicPackage>? configure = null)
    {
        try
        {
            var package = SampleComicBuilder.BuildPackage();
            if (package.Manifest.Pages.Count != 12)
                throw new InvalidDataException("The published application must include all 12 demo pages.");
            configure?.Invoke(package);
            using var stream = new MemoryStream();
            ComicArchiveWriter.Save(package, stream);
            stream.Position = 0;
            using var archive = ComicArchiveReader.Open(stream, leaveOpen: true);
            var renderer = new ComicPageRenderer();
            foreach (var index in new[] { 0, 5, 11 })
            {
                var page = archive.Manifest.Pages[index];
                using var bitmap = renderer.RenderPageToBitmap(archive, page.Id, "it", 192);
                if (bitmap.Width != 192 || bitmap.Height <= 0 || bitmap.GetPixels() == IntPtr.Zero)
                    throw new InvalidDataException($"Page {index + 1} could not be rendered.");
            }
            Console.WriteLine($"ComicISO smoke test passed: {package.Manifest.Pages.Count} pages, {package.Manifest.Fonts.Count} embedded fonts, native renderer operational.");
            return 0;
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine(ex);
            return 1;
        }
    }
}
