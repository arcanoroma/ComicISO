using ComicISO.Format;

namespace ComicISO.Editor;

/// <summary>
/// Changes reading order while retaining page IDs, artwork paths and all linked data.
/// </summary>
public static class EditorPageOrder
{
    /// <summary>
    /// Moves a page to a gap in the current sequence (0 before the first page,
    /// Count after the last page) and returns its resulting zero-based index.
    /// </summary>
    public static int MovePage(ComicPackage package, string pageId, int insertionIndex)
    {
        ArgumentNullException.ThrowIfNull(package);
        ArgumentException.ThrowIfNullOrWhiteSpace(pageId);
        ArgumentOutOfRangeException.ThrowIfNegative(insertionIndex);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(insertionIndex, package.Manifest.Pages.Count);

        var pages = package.Manifest.Pages;
        var oldIndex = pages.FindIndex(page => string.Equals(page.Id, pageId, StringComparison.OrdinalIgnoreCase));
        if (oldIndex < 0)
            throw new KeyNotFoundException($"Page '{pageId}' was not found.");

        var newIndex = insertionIndex > oldIndex ? insertionIndex - 1 : insertionIndex;
        if (newIndex != oldIndex)
        {
            var page = pages[oldIndex];
            pages.RemoveAt(oldIndex);
            pages.Insert(newIndex, page);
        }
        return newIndex;
    }
}
