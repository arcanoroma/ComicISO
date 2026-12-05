using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Threading;

namespace ComicISO.UI;

public sealed class PageWheelNavigator : IDisposable
{
    private readonly ScrollViewer _viewer;
    private readonly Func<int, bool> _canTurn;
    private readonly Action<int> _turn;
    private readonly PageTurnResistance _resistance = new();
    private readonly WheelPageAnchor _anchor = new();
    private int _anchorDirection;
    private readonly TextBlock _label = new() { FontSize = 11, Foreground = StudioTheme.Accent };
    private readonly ProgressBar _progress = new() { Minimum = 0, Maximum = 1, Height = 2, Margin = new Thickness(0, 6, 0, 0) };
    private readonly DispatcherTimer _dismiss = new() { Interval = TimeSpan.FromMilliseconds(750) };

    public Border Hint { get; }

    public PageWheelNavigator(ScrollViewer viewer, Func<int, bool> canTurn, Action<int> turn)
    {
        _viewer = viewer;
        _canTurn = canTurn;
        _turn = turn;
        Hint = new Border
        {
            Background = StudioTheme.Brush("#F01B2C46"), BorderBrush = StudioTheme.Brush("#4C79AF"), BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(12), Padding = new Thickness(16, 10), Margin = new Thickness(12, 18),
            HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Bottom,
            IsHitTestVisible = false, IsVisible = false,
            Child = new StackPanel { Children = { _label, _progress } }
        };
        viewer.AddHandler(InputElement.PointerWheelChangedEvent, OnWheel, RoutingStrategies.Tunnel, handledEventsToo: true);
        _dismiss.Tick += OnDismiss;
    }

    private void OnWheel(object? sender, PointerWheelEventArgs e)
    {
        if ((e.KeyModifiers & (KeyModifiers.Control | KeyModifiers.Meta | KeyModifiers.Shift)) != 0 || Math.Abs(e.Delta.Y) <= Math.Abs(e.Delta.X))
        {
            Reset();
            return;
        }
        var direction = e.Delta.Y < 0 ? 1 : -1;
        if (_anchor.Consume(Environment.TickCount64))
        {
            e.Handled = true;
            PinToEdge();
            return;
        }
        var maximum = Math.Max(0, _viewer.Extent.Height - _viewer.Viewport.Height);
        var atTop = _viewer.Offset.Y <= 1;
        var atBottom = _viewer.Offset.Y >= maximum - 1;
        if ((direction > 0 ? !atBottom : !atTop) || !_canTurn(direction))
        {
            Reset();
            return;
        }

        e.Handled = true;
        var turn = _resistance.Push(e.Delta.Y, atTop, atBottom, Environment.TickCount64);
        if (turn != 0)
        {
            Hide();
            _turn(turn);
            _anchorDirection = turn;
            _anchor.Start(Environment.TickCount64);
            Dispatcher.UIThread.Post(() =>
            {
                _viewer.UpdateLayout();
                PinToEdge();
            }, DispatcherPriority.Loaded);
            return;
        }
        if (_resistance.Progress <= 0)
            return;
        _label.Text = direction > 0 ? "Scorri ancora per la pagina successiva" : "Scorri ancora per la pagina precedente";
        _progress.Value = _resistance.Progress;
        Hint.VerticalAlignment = direction > 0 ? VerticalAlignment.Bottom : VerticalAlignment.Top;
        Hint.IsVisible = true;
        _dismiss.Stop();
        _dismiss.Start();
    }

    public void Reset()
    {
        _resistance.Reset();
        _anchor.Reset();
        Hide();
    }

    private void PinToEdge()
    {
        var y = _anchorDirection > 0 ? 0 : Math.Max(0, _viewer.Extent.Height - _viewer.Viewport.Height);
        _viewer.Offset = new Vector(_viewer.Offset.X, y);
    }

    private void OnDismiss(object? sender, EventArgs e) => Reset();
    private void Hide() { _dismiss.Stop(); Hint.IsVisible = false; }

    public void Dispose()
    {
        Reset();
        _dismiss.Tick -= OnDismiss;
        _viewer.RemoveHandler(InputElement.PointerWheelChangedEvent, OnWheel);
    }
}
