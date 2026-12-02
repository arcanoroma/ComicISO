using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Threading;

namespace ComicISO.Editor;

/// <summary>
/// Animated CoverFlow strip displayed at the bottom of the Editor while importing comics.
/// Imported page thumbnails enter smoothly from left to right with depth scaling and fading.
/// </summary>
public sealed class ImportCoverFlowControl : Control
{
    private sealed class CoverItem : IDisposable
    {
        public required Bitmap Image { get; init; }
        public required int PageNumber { get; init; }
        public double CurrentSlot { get; set; } // Smoothly animated slot index (0 = leftmost entering, increases rightward)
        public double TargetSlot { get; set; }

        public void Dispose() => Image.Dispose();
    }

    private const int MaxVisibleItems = 11;
    private readonly List<CoverItem> _items = [];
    private readonly DispatcherTimer _animTimer;

    public ImportCoverFlowControl()
    {
        Height = 132;
        IsVisible = false;
        ClipToBounds = true;

        _animTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(16) };
        _animTimer.Tick += (_, _) =>
        {
            if (!IsVisible || _items.Count == 0)
                return;

            var anyMoving = false;
            foreach (var item in _items)
            {
                var diff = item.TargetSlot - item.CurrentSlot;
                if (Math.Abs(diff) > 0.005)
                {
                    item.CurrentSlot += diff * 0.22;
                    anyMoving = true;
                }
                else
                {
                    item.CurrentSlot = item.TargetSlot;
                }
            }

            if (anyMoving)
                InvalidateVisual();
        };
    }

    public void BeginImport()
    {
        ClearItems();
        IsVisible = true;
        _animTimer.Start();
        InvalidateVisual();
    }

    public void AddThumbnail(int pageNumber, byte[] pngBytes)
    {
        if (pngBytes.Length == 0)
            return;

        // Shift all existing pages one slot to the right (entering from left -> flowing right)
        foreach (var existing in _items)
            existing.TargetSlot += 1.0;

        using var ms = new MemoryStream(pngBytes);
        var bmp = new Bitmap(ms);

        // New page enters from the left edge (-1.2) and glides into slot 0
        _items.Insert(0, new CoverItem
        {
            Image = bmp,
            PageNumber = pageNumber,
            CurrentSlot = -1.2,
            TargetSlot = 0.0
        });

        while (_items.Count > MaxVisibleItems)
        {
            var oldest = _items[^1];
            _items.RemoveAt(_items.Count - 1);
            oldest.Dispose();
        }

        InvalidateVisual();
    }

    public void EndImport()
    {
        _animTimer.Stop();
        IsVisible = false;
        ClearItems();
    }

    private void ClearItems()
    {
        foreach (var item in _items)
            item.Dispose();
        _items.Clear();
    }

    public override void Render(DrawingContext context)
    {
        base.Render(context);
        if (Bounds.Width <= 0 || Bounds.Height <= 0)
            return;

        // Subtle dark CoverFlow stage background
        var bg = new LinearGradientBrush
        {
            StartPoint = new RelativePoint(0, 0, RelativeUnit.Relative),
            EndPoint = new RelativePoint(0, 1, RelativeUnit.Relative),
            GradientStops =
            {
                new GradientStop(Color.Parse("#14171E"), 0),
                new GradientStop(Color.Parse("#1D212B"), 1)
            }
        };
        context.FillRectangle(bg, new Rect(0, 0, Bounds.Width, Bounds.Height));
        context.DrawLine(new Pen(new SolidColorBrush(Color.Parse("#2D313B")), 1), new Point(0, 0), new Point(Bounds.Width, 0));

        if (_items.Count == 0)
            return;

        var centerSlot = 2.0; // Focal point near left-center as pages glide left -> right
        var spacing = Math.Clamp(Bounds.Width / 9.5, 84, 128);
        var startX = 76.0;
        var centerY = Bounds.Height / 2.0 - 4;

        // Draw far items first, focal items last (proper CoverFlow Z-order)
        var ordered = _items
            .OrderByDescending(i => Math.Abs(i.CurrentSlot - centerSlot))
            .ToList();

        var shadowBrush = new SolidColorBrush(Color.FromArgb(135, 0, 0, 0));
        var framePen = new Pen(new SolidColorBrush(Color.FromArgb(200, 255, 255, 255)), 1.4);
        var focalPen = new Pen(new SolidColorBrush(Color.FromRgb(74, 144, 255)), 2.2);

        foreach (var item in ordered)
        {
            var dist = Math.Abs(item.CurrentSlot - centerSlot);
            var scale = Math.Clamp(1.06 - dist * 0.085, 0.58, 1.06);
            var opacity = Math.Clamp(1.0 - dist * 0.12, 0.25, 1.0);

            var aspect = item.Image.Size.Width / Math.Max(1.0, item.Image.Size.Height);
            var h = 96.0 * scale;
            var w = Math.Clamp(h * aspect, 42, 110);

            var cx = startX + item.CurrentSlot * spacing;
            if (cx + w < -20 || cx - w > Bounds.Width + 20)
                continue;

            var rect = new Rect(cx - w / 2.0, centerY - h / 2.0, w, h);

            using (context.PushOpacity(opacity))
            {
                // Drop shadow
                context.DrawRectangle(shadowBrush, null, new Rect(rect.X + 4, rect.Y + 6, rect.Width, rect.Height), 4, 4);

                // Page thumbnail
                context.DrawImage(item.Image, rect);
                context.DrawRectangle(null, dist < 0.65 ? focalPen : framePen, rect, 3, 3);

                // Tiny page number pill
                var label = new FormattedText(
                    $"p.{item.PageNumber}",
                    CultureInfo.InvariantCulture,
                    FlowDirection.LeftToRight,
                    new Typeface(FontFamily.Default, FontStyle.Normal, FontWeight.SemiBold),
                    10,
                    Brushes.White);
                var pillRect = new Rect(rect.Center.X - (label.Width + 8) / 2.0, rect.Bottom + 3, label.Width + 8, label.Height + 2);
                context.DrawRectangle(new SolidColorBrush(Color.FromArgb(180, 15, 18, 24)), null, pillRect, 3, 3);
                context.DrawText(label, new Point(pillRect.X + 4, pillRect.Y + 1));
            }
        }
    }
}
