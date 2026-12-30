using Microsoft.Maui.Controls.Shapes;
using PdfTricc.Features.AiChat.Pages;
using PdfTricc.UI.Controls;
using PdfTricc.UI.Themes;

namespace PdfTricc.Features.AiChat.Views;

internal sealed class ChatDock : Grid
{
    private const string SpotXKey = "cho-nut-tro-ly-x";
    private const string SpotYKey = "cho-nut-tro-ly-y";
    private const double ButtonSize = 54;
    private const double HomeGap = 20; 
    private const double Edge = 8;
    private const double DragThreshold = 6;

    private readonly Func<ChatViewModel> _chat;
    private readonly double _bottom;
    private readonly Border _bubble;
    private readonly Border _ring;
    private readonly Grid _dock;
    private ChatPanel? _panel;
    private Point _spot; 
    private Point? _press;
    private bool _isDragged;
    private bool _isOpening;

    /// <param name="chat">Chỉ gọi khi mở khung chat lần đầu.</param>
    /// <param name="bottom">Chiều cao mép dưới của màn mà nút không được che.</param>
    public ChatDock(View screen, Func<ChatViewModel> chat, double bottom = 0)
    {
        (_chat, _bottom) = (chat, bottom);
        ColumnDefinitions = [new(GridLength.Star), new(GridLength.Auto)];
        _ring = Round();
        (_ring.InputTransparent, _ring.Opacity, _ring.StrokeThickness, _ring.Stroke, _ring.BackgroundColor) = (true, 0, 3, new SolidColorBrush(ShadcnColors.AccentPurple), Colors.Transparent);
        _bubble = Round();
        _bubble.Background = new LinearGradientBrush([new GradientStop(ShadcnColors.AccentIndigo, 0), new GradientStop(ShadcnColors.AccentPurple, 1)], new Point(0, 0), new Point(1, 1));
        _bubble.Shadow = new Shadow { Brush = new SolidColorBrush(ShadcnColors.AccentPurple), Opacity = 0.4f, Radius = 12, Offset = new Point(0, 3) };
        _bubble.Content = new Label { Text = LucideIcons.Sparkles, FontFamily = ShadTheme.FontIcon, FontSize = 24, TextColor = Colors.White, HorizontalOptions = LayoutOptions.Center, VerticalOptions = LayoutOptions.Center };
        ToolTipProperties.SetText(_bubble, "Trợ lý AI. Giữ và kéo để chuyển chỗ");
        var tap = new TapGestureRecognizer();
        tap.Tapped += (_, _) =>
        {
            if (!_isDragged) 
            {
                OpenAsync().FireAndForget();
            }
        };
        _bubble.GestureRecognizers.Add(tap);

        var line = new BoxView();
        line.SetToken(BoxView.ColorProperty, ShadToken.Border);
        _dock = new Grid { IsVisible = false, ColumnDefinitions = [new(new GridLength(ShadTheme.Hairline)), new(new GridLength(340))] };
        _dock.SetToken(BackgroundColorProperty, ShadToken.Card);
        _dock.Add(line, 0);

        this.Add(screen, 0);
        this.Add(_ring, 0);
        this.Add(_bubble, 0);
        this.Add(_dock, 1);
        SizeChanged += (_, _) => Place();
        HookPointer();
        PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(IsVisible) && IsVisible && _press is null)
            {
                ReadSpot(); // vừa quay lại tab này: nút có thể đã được kéo đi ở màn khác
            }
        };
        ReadSpot();
    }

    private static Border Round() => new()
    {
        WidthRequest = ButtonSize, HeightRequest = ButtonSize, Padding = 0, StrokeThickness = 0, StrokeShape = new RoundRectangle { CornerRadius = ButtonSize / 2 },
        HorizontalOptions = LayoutOptions.Start, VerticalOptions = LayoutOptions.Start, ZIndex = 3,
    };

    // Lúc nút đang hiện thì khung chat đóng, nên vùng xem rộng bằng cả màn.
    private Size Room => new(Math.Max(0, Width - ButtonSize - (2 * Edge)), Math.Max(0, Height - _bottom - ButtonSize - (2 * Edge)));

    private void ReadSpot()
    {
        _spot = new Point(Preferences.Default.Get(SpotXKey, -1d), Preferences.Default.Get(SpotYKey, -1d));
        Place();
    }

    private void Place()
    {
        if (Width <= 0 || Height <= 0)
        {
            return;
        }

        var (left, top) = _spot.X < 0
            ? (Width - ButtonSize - HomeGap, Height - _bottom - ButtonSize - HomeGap)
            : (Edge + (_spot.X * Room.Width), Edge + (_spot.Y * Room.Height));
        _bubble.Margin = _ring.Margin = new Thickness(Math.Max(0, left), Math.Max(0, top), 0, 0);
    }

    private async Task OpenAsync()
    {
        if (_isOpening || _dock.IsVisible)
        {
            return;
        }

        _isOpening = true;
        try
        {
            await Task.WhenAll(Motion.RippleAsync(_ring), Motion.VanishAsync(_bubble));
            if (_panel is null)
            {
                _panel = new ChatPanel(_chat());
                _panel.CloseRequested += (_, _) => Collapse();
                _panel.CollapseRequested += (_, _) => Collapse();
                _dock.Add(_panel, 1);
            }

            _bubble.IsVisible = false;
            _dock.IsVisible = true;
            Motion.Enter(_dock, fromX: 24);
        }
        catch (Exception ex)
        {
            Log.Error(ex, "Không mở được khung chat");
            Motion.Pop(_bubble);
            return;
        }
        finally
        {
            _isOpening = false;
        }

        var chat = (ChatViewModel)_panel.BindingContext;
        chat.RefreshReadyAsync().FireAndForget();
        chat.RestoreAsync().FireAndForget();
    }

    private void Collapse()
    {
        _dock.IsVisible = false;
        _bubble.IsVisible = true;
        Motion.Pop(_bubble);
    }

    private void HookPointer()
    {
#if WINDOWS
        _bubble.HandlerChanged += (_, _) =>
        {
            if (_bubble.Handler?.PlatformView is not Microsoft.UI.Xaml.UIElement element)
            {
                return;
            }

            element.PointerEntered += (_, _) =>
            {
                if (_press is null && !_isOpening)
                {
                    Motion.Spin(_bubble);
                }
            };
            element.PointerPressed += (_, e) =>
            {
                var point = e.GetCurrentPoint(null);
                if (point.Properties.IsLeftButtonPressed && !_isOpening)
                {
                    (_press, _isDragged) = (new Point(point.Position.X, point.Position.Y), false);
                    element.CapturePointer(e.Pointer);
                    Motion.Resize(_bubble, 0.86, 90);
                }
            };
            element.PointerMoved += (_, e) =>
            {
                var now = e.GetCurrentPoint(null).Position;
                Drag(new Point(now.X, now.Y));
            };
            element.PointerReleased += (_, e) =>
            {
                Drop();
                element.ReleasePointerCapture(e.Pointer);
            };
            element.PointerCaptureLost += (_, _) => Drop();
        };
#endif
    }

    private void Drag(Point now)
    {
        if (_press is not { } press || (!_isDragged && press.Distance(now) < DragThreshold))
        {
            return;
        }

        if (!_isDragged)
        {
            _isDragged = true;
            _bubble.AbortAnimation("TranslateTo");
            Motion.Resize(_bubble, 1, 140);
        }

        // Trong lúc kéo chỉ dịch hình, thả ra mới đổi bố cục.
        var margin = _bubble.Margin;
        _bubble.TranslationX = Math.Clamp(margin.Left + now.X - press.X, Edge, Edge + Room.Width) - margin.Left;
        _bubble.TranslationY = Math.Clamp(margin.Top + now.Y - press.Y, Edge, Edge + Room.Height) - margin.Top;
    }

    private void Drop()
    {
        if (_press is null)
        {
            return;
        }

        _press = null;
        if (!_isDragged)
        {
            Motion.Resize(_bubble, 1, 160);
            return;
        }

        var room = Room;
        _spot = new Point(
            room.Width > 0 ? Math.Clamp((_bubble.Margin.Left + _bubble.TranslationX - Edge) / room.Width, 0, 1) : 0,
            room.Height > 0 ? Math.Clamp((_bubble.Margin.Top + _bubble.TranslationY - Edge) / room.Height, 0, 1) : 0);
        Preferences.Default.Set(SpotXKey, _spot.X);
        Preferences.Default.Set(SpotYKey, _spot.Y);
        (_bubble.TranslationX, _bubble.TranslationY) = (0, 0);
        Place();
        Dispatcher.Dispatch(() => _isDragged = false); // sau khi lần bấm lúc thả chuột đã qua
    }
}
