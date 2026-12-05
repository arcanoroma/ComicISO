using System.Collections.ObjectModel;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Threading;
using Avalonia.VisualTree;
using ComicISO.Format;

namespace ComicISO.Editor;

/// <summary>
/// Handles page-card gestures, insertion feedback and scrolling during a drag.
/// Only a drag originating in this list and in the current document can reorder it.
/// </summary>
internal sealed class PageCardDragDrop : IDisposable
{
    private sealed record PageDragData(ComicPackage Package, PageCardItem Card);

    private static readonly DataFormat<PageDragData> PageFormat =
        DataFormat.CreateInProcessFormat<PageDragData>("ComicISO.PageCard");

    private readonly ListBox _list;
    private readonly ObservableCollection<PageCardItem> _cards;
    private readonly Func<ComicPackage> _getPackage;
    private readonly Action<string, int> _reorder;
    private readonly DispatcherTimer _scrollTimer = new() { Interval = TimeSpan.FromMilliseconds(70) };
    private PointerPressedEventArgs? _press;
    private PageDragData? _candidate;
    private PageDragData? _activeDrag;
    private Point _pressPosition;
    private Point _dragPosition;

    public Border Indicator { get; } = new()
    {
        Height = 3,
        Background = new SolidColorBrush(Color.Parse("#8AB4F8")),
        CornerRadius = new CornerRadius(1.5),
        VerticalAlignment = Avalonia.Layout.VerticalAlignment.Top,
        IsHitTestVisible = false,
        IsVisible = false
    };

    public event Action<Exception>? DragFailed;

    public PageCardDragDrop(
        ListBox list,
        ObservableCollection<PageCardItem> cards,
        Func<ComicPackage> getPackage,
        Action<string, int> reorder)
    {
        _list = list;
        _cards = cards;
        _getPackage = getPackage;
        _reorder = reorder;

        list.AddHandler(InputElement.PointerPressedEvent, OnPointerPressed, RoutingStrategies.Tunnel);
        list.AddHandler(InputElement.PointerMovedEvent, OnPointerMoved, RoutingStrategies.Tunnel, handledEventsToo: true);
        list.AddHandler(InputElement.PointerReleasedEvent, OnPointerReleased, RoutingStrategies.Tunnel, handledEventsToo: true);
        DragDrop.SetAllowDrop(list, true);
        list.AddHandler(DragDrop.DragOverEvent, OnDragOver);
        list.AddHandler(DragDrop.DragLeaveEvent, OnDragLeave);
        list.AddHandler(DragDrop.DropEvent, OnDrop);
        _scrollTimer.Tick += OnScrollTick;
    }

    private void OnPointerPressed(object? sender, PointerPressedEventArgs e)
    {
        _press = null;
        _candidate = null;
        if (_activeDrag is not null || _cards.Count < 2 || !e.GetCurrentPoint(_list).Properties.IsLeftButtonPressed)
            return;

        var container = (e.Source as Visual)?.GetSelfAndVisualAncestors().OfType<ListBoxItem>().FirstOrDefault();
        if (container?.DataContext is not PageCardItem card || !_cards.Contains(card))
            return;

        _press = e;
        _pressPosition = e.GetPosition(_list);
        _candidate = new PageDragData(_getPackage(), card);
    }

    private async void OnPointerMoved(object? sender, PointerEventArgs e)
    {
        if (_press is null || _candidate is null || _activeDrag is not null)
            return;
        if (!e.GetCurrentPoint(_list).Properties.IsLeftButtonPressed ||
            !ReferenceEquals(_candidate.Package, _getPackage()) || !_cards.Contains(_candidate.Card))
        {
            _press = null;
            _candidate = null;
            return;
        }

        var movement = e.GetPosition(_list) - _pressPosition;
        if (Math.Abs(movement.X) < 6 && Math.Abs(movement.Y) < 6)
            return;

        var press = _press;
        _activeDrag = _candidate;
        _press = null;
        _candidate = null;
        e.Handled = true;
        try
        {
            var data = new DataTransfer();
            data.Add(DataTransferItem.Create(PageFormat, _activeDrag));
            await DragDrop.DoDragDropAsync(press, data, DragDropEffects.Move);
        }
        catch (Exception ex)
        {
            DragFailed?.Invoke(ex);
        }
        finally
        {
            _activeDrag = null;
            HideTarget();
        }
    }

    private void OnPointerReleased(object? sender, PointerReleasedEventArgs e)
    {
        _press = null;
        _candidate = null;
    }

    private bool IsValidDrag(DragEventArgs e) =>
        _activeDrag is not null &&
        ReferenceEquals(e.DataTransfer.TryGetValue(PageFormat), _activeDrag) &&
        ReferenceEquals(_activeDrag.Package, _getPackage()) &&
        _cards.Contains(_activeDrag.Card);

    private void OnDragOver(object? sender, DragEventArgs e)
    {
        e.Handled = true;
        if (!IsValidDrag(e))
        {
            e.DragEffects = DragDropEffects.None;
            HideTarget();
            return;
        }

        e.DragEffects = DragDropEffects.Move;
        _dragPosition = e.GetPosition(_list);
        ShowTarget();
        _scrollTimer.Start();
    }

    private void OnDragLeave(object? sender, DragEventArgs e) => HideTarget();

    private void OnDrop(object? sender, DragEventArgs e)
    {
        e.Handled = true;
        e.DragEffects = DragDropEffects.None;
        HideTarget();
        if (!IsValidDrag(e))
            return;

        var (index, _) = GetTarget(e.GetPosition(_list));
        _reorder(_activeDrag!.Card.PageId, index);
        e.DragEffects = DragDropEffects.Move;
    }

    private (int Index, double Y) GetTarget(Point position)
    {
        var index = _cards.Count;
        var markerY = _list.Bounds.Height;
        foreach (var container in _list.GetRealizedContainers().OrderBy(_list.IndexFromContainer))
        {
            var containerIndex = _list.IndexFromContainer(container);
            if (containerIndex < 0 || container.TranslatePoint(default, _list) is not { } top)
                continue;

            if (position.Y < top.Y + container.Bounds.Height / 2)
                return (containerIndex, top.Y);

            index = containerIndex + 1;
            markerY = top.Y + container.Bounds.Height;
        }
        return (index, markerY);
    }

    private void ShowTarget()
    {
        var (_, y) = GetTarget(_dragPosition);
        Indicator.Margin = new Thickness(8, Math.Clamp(y, 0, Math.Max(0, _list.Bounds.Height - 3)), 8, 0);
        Indicator.IsVisible = true;
    }

    private void HideTarget()
    {
        _scrollTimer.Stop();
        Indicator.IsVisible = false;
    }

    private void OnScrollTick(object? sender, EventArgs e)
    {
        if (_activeDrag is null || !ReferenceEquals(_activeDrag.Package, _getPackage()))
        {
            HideTarget();
            return;
        }

        var scroll = _list.GetVisualDescendants().OfType<ScrollViewer>().FirstOrDefault();
        if (scroll is null)
            return;
        if (_dragPosition.Y < 40)
            scroll.LineUp();
        else if (_dragPosition.Y > _list.Bounds.Height - 40)
            scroll.LineDown();
        ShowTarget();
    }

    public void Dispose()
    {
        HideTarget();
        _scrollTimer.Tick -= OnScrollTick;
        _list.RemoveHandler(InputElement.PointerPressedEvent, OnPointerPressed);
        _list.RemoveHandler(InputElement.PointerMovedEvent, OnPointerMoved);
        _list.RemoveHandler(InputElement.PointerReleasedEvent, OnPointerReleased);
        _list.RemoveHandler(DragDrop.DragOverEvent, OnDragOver);
        _list.RemoveHandler(DragDrop.DragLeaveEvent, OnDragLeave);
        _list.RemoveHandler(DragDrop.DropEvent, OnDrop);
    }
}
