using System.ComponentModel;
using Avalonia.Media.Imaging;

namespace ComicISO.Editor;

internal sealed class PageCardItem : INotifyPropertyChanged, IDisposable
{
    private int _pageNumber;

    public required int PageNumber
    {
        get => _pageNumber;
        set
        {
            if (_pageNumber == value)
                return;
            _pageNumber = value;
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(PageNumber)));
        }
    }

    public required string PageId { get; init; }
    public Bitmap? Thumbnail { get; init; }
    public event PropertyChangedEventHandler? PropertyChanged;
    public void Dispose() => Thumbnail?.Dispose();
}
