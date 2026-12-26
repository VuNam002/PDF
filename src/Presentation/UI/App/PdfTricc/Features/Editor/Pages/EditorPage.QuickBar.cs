namespace PdfTricc.Features.Editor.Pages;

/// <summary>Chỗ đứng của thanh công cụ nhanh, và kéo nó đi khi đang thu thành ô tròn.</summary>
public partial class EditorPage
{
    private const string QuickSpotXKey = "cho-thanh-nhanh-x";
    private const string QuickSpotYKey = "cho-thanh-nhanh-y";
    private const double QuickEdge = 8; // khoảng hở với mép vùng xem
    private const double QuickDragThreshold = 6;

    // Chỗ của ô tròn theo tỉ lệ 0..1 của vùng xem, để đổi cỡ cửa sổ vẫn đúng góc đã chọn. Âm là chưa kéo lần nào.
    private Point _quickSpot = new(Preferences.Default.Get(QuickSpotXKey, -1d), Preferences.Default.Get(QuickSpotYKey, -1d));
    private Point? _quickPress; // chỗ con trỏ lúc nhấn xuống, null là không nhấn
    private bool _isQuickDragged;

    private Size QuickRoom => new(Math.Max(0, Viewer.Width - QuickCircle - 2 * QuickEdge), Math.Max(0, Viewer.Height - QuickCircle - 2 * QuickEdge));

    private void PlaceQuickBar()
    {
        if (Viewer.Width <= 0 || Viewer.Height <= 0)
        {
            return;
        }

        var full = QuickBarFull;
        var (left, top) = _quickSpot.X < 0
            ? (14, (Viewer.Height - full) / 2)
            : (QuickEdge + _quickSpot.X * QuickRoom.Width, QuickEdge + _quickSpot.Y * QuickRoom.Height);
        if (!_isQuickBarFolded)
        {
            top = Math.Min(top, Viewer.Height - full - QuickEdge); // mở ra không được tràn xuống dưới
        }

        QuickBar.Margin = new Thickness(left, Math.Max(QuickEdge, top), 0, 0);
    }

    private void OnToggleQuickBar(object? sender, EventArgs e)
    {
        if (!_isQuickDragged) // thả chuột sau khi kéo cũng tính là một lần bấm
        {
            FoldQuickBarAsync(!_isQuickBarFolded).FireAndForget();
        }
    }

    private void HookQuickDrag()
    {
#if WINDOWS
        QuickToggle.HandlerChanged += (_, _) =>
        {
            if (QuickToggle.Handler?.PlatformView is not Microsoft.UI.Xaml.UIElement element)
            {
                return;
            }

            // Nút tự nhận hết sự kiện chuột nên phải xin nghe cả những sự kiện đã được xử lý.
            element.AddHandler(Microsoft.UI.Xaml.UIElement.PointerPressedEvent, new Microsoft.UI.Xaml.Input.PointerEventHandler((_, e) =>
            {
                var point = e.GetCurrentPoint(null);
                if (_isQuickBarFolded && point.Properties.IsLeftButtonPressed)
                {
                    _quickPress = new Point(point.Position.X, point.Position.Y);
                }
            }), true);
            element.AddHandler(Microsoft.UI.Xaml.UIElement.PointerMovedEvent, new Microsoft.UI.Xaml.Input.PointerEventHandler((_, e) =>
            {
                var now = e.GetCurrentPoint(null).Position;
                DragQuickBar(new Point(now.X, now.Y));
            }), true);
            element.AddHandler(Microsoft.UI.Xaml.UIElement.PointerReleasedEvent, new Microsoft.UI.Xaml.Input.PointerEventHandler((_, _) => DropQuickBar()), true);
            element.AddHandler(Microsoft.UI.Xaml.UIElement.PointerCaptureLostEvent, new Microsoft.UI.Xaml.Input.PointerEventHandler((_, _) => DropQuickBar()), true);
        };
#endif
    }

    private void DragQuickBar(Point now)
    {
        if (_quickPress is not { } press || (!_isQuickDragged && press.Distance(now) < QuickDragThreshold))
        {
            return;
        }

        if (!_isQuickDragged)
        {
            _isQuickDragged = true;
            QuickBar.AbortAnimation("TranslateTo");
        }

        // Trong lúc kéo chỉ dịch hình, thả ra mới đổi bố cục: khỏi dàn lại trang theo từng nhịp chuột.
        var margin = QuickBar.Margin;
        QuickBar.TranslationX = Math.Clamp(margin.Left + now.X - press.X, QuickEdge, QuickEdge + QuickRoom.Width) - margin.Left;
        QuickBar.TranslationY = Math.Clamp(margin.Top + now.Y - press.Y, QuickEdge, QuickEdge + QuickRoom.Height) - margin.Top;
    }

    private void DropQuickBar()
    {
        if (_quickPress is null)
        {
            return;
        }

        _quickPress = null;
        if (!_isQuickDragged)
        {
            return;
        }

        var room = QuickRoom;
        _quickSpot = new Point(
            room.Width > 0 ? Math.Clamp((QuickBar.Margin.Left + QuickBar.TranslationX - QuickEdge) / room.Width, 0, 1) : 0,
            room.Height > 0 ? Math.Clamp((QuickBar.Margin.Top + QuickBar.TranslationY - QuickEdge) / room.Height, 0, 1) : 0);
        Preferences.Default.Set(QuickSpotXKey, _quickSpot.X);
        Preferences.Default.Set(QuickSpotYKey, _quickSpot.Y);
        (QuickBar.TranslationX, QuickBar.TranslationY) = (0, 0);
        PlaceQuickBar();
        Dispatcher.Dispatch(() => _isQuickDragged = false); // sau khi lần bấm lúc thả chuột đã qua
    }
}
