using Microsoft.Maui.Controls.Shapes;
using Microsoft.Maui.Layouts;
using PdfTricc.UI.Controls;
using PdfTricc.UI.Themes;

namespace PdfTricc.Features.Editor.Views;

/// <summary>
/// Bấm con lăn chuột để cuộn: hiện một nút mũi tên tại chỗ bấm, đưa chuột ra xa nút về phía nào thì trang chạy về phía đó, càng xa càng nhanh.
/// Bấm thêm lần nữa, lăn chuột hay gõ phím bất kỳ là dừng. Giữ con lăn rồi kéo thì thả ra là dừng.
/// </summary>
public sealed partial class PdfPagesView
{
    private const double GlideMark = 54;
    private const double GlideRest = 14; // ở gần nút hơn chừng này thì đứng yên
    private const double GlideFastest = 9; // điểm ảnh mỗi mili giây
    private const int GlidePagePause = 600; // xem từng trang: nghỉ chừng này rồi mới sang trang kế tiếp

    private readonly AbsoluteLayout _glideShield = new() { IsVisible = false, BackgroundColor = Colors.Transparent }; // hứng chuột để không chạm vào trang bên dưới
    private readonly Border _glideMark = new() { StrokeThickness = 1, StrokeShape = new RoundRectangle { CornerRadius = GlideMark / 2 } };
    private readonly Label _glideUp = GlideArrow(LucideIcons.ChevronUp, LayoutOptions.Center, LayoutOptions.Start);
    private readonly Label _glideDown = GlideArrow(LucideIcons.ChevronDown, LayoutOptions.Center, LayoutOptions.End);
    private readonly Label _glideLeft = GlideArrow(LucideIcons.ChevronLeft, LayoutOptions.Start, LayoutOptions.Center);
    private readonly Label _glideRight = GlideArrow(LucideIcons.ChevronRight, LayoutOptions.End, LayoutOptions.Center);

    private static Label GlideArrow(string icon, LayoutOptions across, LayoutOptions down) =>
        new() { Text = icon, FontFamily = ShadTheme.FontIcon, FontSize = 18, HorizontalOptions = across, VerticalOptions = down };

    private void BuildGlide()
    {
        var dot = new BoxView { WidthRequest = 6, HeightRequest = 6, CornerRadius = 3, HorizontalOptions = LayoutOptions.Center, VerticalOptions = LayoutOptions.Center };
        dot.SetToken(BoxView.ColorProperty, ShadToken.Foreground);
        _glideMark.Content = new Grid { Padding = 3, Children = { _glideUp, _glideDown, _glideLeft, _glideRight, dot } };
        _glideMark.SetToken(BackgroundColorProperty, ShadToken.Card);
        _glideMark.SetToken(Border.StrokeProperty, ShadToken.Border);
        _glideMark.Shadow = new Shadow { Brush = Brush.Black, Opacity = 0.25f, Radius = 10, Offset = new Point(0, 2) };
        _glideShield.Children.Add(_glideMark);
#if WINDOWS
        HandlerChanged += (_, _) => HookGlide();
        Unloaded += (_, _) => EndGlide();
#endif
    }

#if WINDOWS
    private Microsoft.UI.Xaml.UIElement? _glideRoot; // khác null là đang cuộn bằng con lăn
    private Window? _glideWindow;
    private Point _glideFrom; // theo cả cửa sổ
    private Point _glideNow;
    private double _glideX;
    private double _glideY;
    private long _glideAt;
    private ulong _glidePressedAt;
    private bool _isGlideDragged; // giữ con lăn mà kéo, không phải bấm rồi thả
    private Microsoft.UI.Xaml.Input.PointerEventHandler? _glidePressed;
    private Microsoft.UI.Xaml.Input.PointerEventHandler? _glideMoved;
    private Microsoft.UI.Xaml.Input.PointerEventHandler? _glideReleased;
    private Microsoft.UI.Xaml.Input.PointerEventHandler? _glideWheeled;

    private double GlideRoomX => Math.Max(0, _canvas.Width - _scroll.Width);

    private double GlideRoomY => Math.Max(0, _canvas.Height - _scroll.Height);

    private void HookGlide()
    {
        if (Handler?.PlatformView is not Microsoft.UI.Xaml.UIElement element)
        {
            return;
        }

        element.AddHandler(Microsoft.UI.Xaml.UIElement.PointerPressedEvent, new Microsoft.UI.Xaml.Input.PointerEventHandler((_, e) =>
        {
            if (_glideRoot is not null)
            {
                EndGlide();
                e.Handled = true;
            }
            else if (e.GetCurrentPoint(null).Properties.PointerUpdateKind == Microsoft.UI.Input.PointerUpdateKind.MiddleButtonPressed)
            {
                BeginGlide(element, e);
            }
        }), true);
    }

    private void BeginGlide(Microsoft.UI.Xaml.UIElement element, Microsoft.UI.Xaml.Input.PointerRoutedEventArgs e)
    {
        var (across, down) = (GlideRoomX > 1, GlideRoomY > 1 || (IsPaged && _rects.Length > Columns));
        if (_rects.Length == 0 || (!across && !down) || element.XamlRoot?.Content is not { } root)
        {
            return; // vừa khít màn hình rồi, không có gì để cuộn
        }

        AutoScroll = 0;
        e.Handled = true;
        var start = e.GetCurrentPoint(null);
        var at = e.GetCurrentPoint(element).Position;
        _glideFrom = _glideNow = new Point(start.Position.X, start.Position.Y);
        (_glideX, _glideY, _glideAt) = (_scroll.ScrollX, _scroll.ScrollY, Environment.TickCount64);
        (_glidePressedAt, _isGlideDragged) = (start.Timestamp, false);
        (_glideLeft.IsVisible, _glideRight.IsVisible, _glideUp.IsVisible, _glideDown.IsVisible) = (across, across, down, down);
        AbsoluteLayout.SetLayoutBounds(_glideMark, new Rect(at.X - GlideMark / 2, at.Y - GlideMark / 2, GlideMark, GlideMark));
        _glideShield.IsVisible = true;
        PointArrows(0, 0);
        Motion.Pop(_glideMark);
        SetCursor(_glideShield, (across, down) switch
        {
            (true, true) => Microsoft.UI.Input.InputSystemCursorShape.SizeAll,
            (true, false) => Microsoft.UI.Input.InputSystemCursorShape.SizeWestEast,
            _ => Microsoft.UI.Input.InputSystemCursorShape.SizeNorthSouth,
        });

        // Nghe ở cả cửa sổ: chuột có thể đã ra ngoài vùng xem.
        _glideRoot = root;
        _glidePressed = (_, args) =>
        {
            if (args.GetCurrentPoint(null).Timestamp != _glidePressedAt) // chính lần bấm mở đầu cũng đi tới đây
            {
                EndGlide();
            }
        };
        _glideMoved = (_, args) =>
        {
            var point = args.GetCurrentPoint(null);
            _glideNow = new Point(point.Position.X, point.Position.Y);
            _isGlideDragged |= point.Properties.IsMiddleButtonPressed && _glideNow.Distance(_glideFrom) > GlideRest;
        };
        _glideReleased = (_, _) =>
        {
            if (_isGlideDragged)
            {
                EndGlide();
            }
        };
        _glideWheeled = (_, _) => EndGlide();
        root.AddHandler(Microsoft.UI.Xaml.UIElement.PointerPressedEvent, _glidePressed, true);
        root.AddHandler(Microsoft.UI.Xaml.UIElement.PointerMovedEvent, _glideMoved, true);
        root.AddHandler(Microsoft.UI.Xaml.UIElement.PointerReleasedEvent, _glideReleased, true);
        root.AddHandler(Microsoft.UI.Xaml.UIElement.PointerWheelChangedEvent, _glideWheeled, true);
        root.PreviewKeyDown += OnGlideKey;
        Microsoft.UI.Xaml.Media.CompositionTarget.Rendering += OnGlideFrame;
        _glideWindow = Window;
        if (_glideWindow is not null)
        {
            _glideWindow.Deactivated += OnGlideWindowLeft;
        }
    }

    private void EndGlide()
    {
        if (_glideRoot is not { } root)
        {
            return;
        }

        _glideRoot = null;
        root.RemoveHandler(Microsoft.UI.Xaml.UIElement.PointerPressedEvent, _glidePressed);
        root.RemoveHandler(Microsoft.UI.Xaml.UIElement.PointerMovedEvent, _glideMoved);
        root.RemoveHandler(Microsoft.UI.Xaml.UIElement.PointerReleasedEvent, _glideReleased);
        root.RemoveHandler(Microsoft.UI.Xaml.UIElement.PointerWheelChangedEvent, _glideWheeled);
        root.PreviewKeyDown -= OnGlideKey;
        Microsoft.UI.Xaml.Media.CompositionTarget.Rendering -= OnGlideFrame;
        if (_glideWindow is not null)
        {
            _glideWindow.Deactivated -= OnGlideWindowLeft;
            _glideWindow = null;
        }

        _glideShield.IsVisible = false;
    }

    private void OnGlideWindowLeft(object? sender, EventArgs e) => EndGlide();

    private void OnGlideKey(object sender, Microsoft.UI.Xaml.Input.KeyRoutedEventArgs e)
    {
        e.Handled = e.Key == global::Windows.System.VirtualKey.Escape; // Esc chỉ dừng cuộn, không bỏ luôn công cụ đang dùng
        EndGlide();
    }

    private void OnGlideFrame(object? sender, object e)
    {
        var now = Environment.TickCount64;
        var passed = Math.Min(now - _glideAt, 100);
        _glideAt = now;
        var (speedX, speedY) = (_glideLeft.IsVisible ? GlideSpeed(_glideNow.X - _glideFrom.X) : 0, _glideUp.IsVisible ? GlideSpeed(_glideNow.Y - _glideFrom.Y) : 0);
        PointArrows(speedX, speedY);
        if (_pendingY is not null || (speedX == 0 && speedY == 0))
        {
            (_glideX, _glideY) = (_pendingY is null ? _scroll.ScrollX : _pendingX, _pendingY ?? _scroll.ScrollY);
            return;
        }

        if (IsPaged && speedY != 0 && (speedY > 0 ? _scroll.ScrollY >= GlideRoomY - 1 : _scroll.ScrollY <= 1))
        {
            if (now - _turnedAt >= GlidePagePause)
            {
                TurnRow(Math.Sign(speedY));
            }

            return;
        }

        _glideX = Math.Clamp(_glideX + speedX * passed, 0, GlideRoomX);
        _glideY = Math.Clamp(_glideY + speedY * passed, 0, GlideRoomY);
        if (Math.Abs(_glideX - _scroll.ScrollX) >= 0.5 || Math.Abs(_glideY - _scroll.ScrollY) >= 0.5)
        {
            _scroll.ScrollToAsync(_glideX, _glideY, false).FireAndForget();
        }
    }

    // Gần nút thì chạy chậm để đọc, ra xa thì nhanh dần để lướt qua nhiều trang.
    private static double GlideSpeed(double away)
    {
        var distance = Math.Abs(away) - GlideRest;
        return distance <= 0 ? 0 : Math.Sign(away) * Math.Min(GlideFastest, 0.02 + 0.00001 * Math.Pow(distance, 2.2));
    }

    private static void SetCursor(VisualElement view, Microsoft.UI.Input.InputSystemCursorShape? shape)
    {
        if (view.Handler?.PlatformView is Microsoft.UI.Xaml.UIElement element)
        {
            typeof(Microsoft.UI.Xaml.UIElement).GetProperty("ProtectedCursor", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)?
                .SetValue(element, shape is { } s ? Microsoft.UI.Input.InputSystemCursor.Create(s) : null);
        }
    }
#endif

    /// <summary>Mũi tên phía đang chạy đậm lên, các phía khác mờ đi.</summary>
    private void PointArrows(double x, double y) =>
        (_glideLeft.Opacity, _glideRight.Opacity, _glideUp.Opacity, _glideDown.Opacity) = (x < 0 ? 1 : 0.5, x > 0 ? 1 : 0.5, y < 0 ? 1 : 0.5, y > 0 ? 1 : 0.5);
}
