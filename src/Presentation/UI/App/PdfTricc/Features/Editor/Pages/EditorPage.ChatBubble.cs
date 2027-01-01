using PdfTricc.Features.AiChat.Views;
using PdfTricc.UI.Controls;

namespace PdfTricc.Features.Editor.Pages;

/// <summary>Nút tròn mở Trợ lý AI: xoay một vòng khi chuột vào, lún xuống khi bấm, toả một vòng sáng rồi mở khung chat; giữ và kéo thì đi theo chuột.</summary>
public partial class EditorPage
{
    private const string BubbleSpotXKey = "cho-nut-tro-ly-x";
    private const string BubbleSpotYKey = "cho-nut-tro-ly-y";
    private const double BubbleSize = 54;
    private const double BubbleHome = 20; // cách góc dưới phải khi chưa kéo lần nào

    // Theo tỉ lệ 0..1 của vùng xem như thanh công cụ nhanh. Âm là chưa kéo lần nào.
    private Point _bubbleSpot = new(Preferences.Default.Get(BubbleSpotXKey, -1d), Preferences.Default.Get(BubbleSpotYKey, -1d));
    private Point? _bubblePress;
    private bool _isBubbleDragged;
    private bool _isChatOpening;

    private Size BubbleRoom => new(Math.Max(0, Viewer.Width - BubbleSize - 2 * QuickEdge), Math.Max(0, Viewer.Height - BubbleSize - 2 * QuickEdge));

    private void PlaceChatBubble()
    {
        if (Viewer.Width <= 0 || Viewer.Height <= 0)
        {
            return;
        }

        var (left, top) = _bubbleSpot.X < 0
            ? (Viewer.Width - BubbleSize - BubbleHome, Viewer.Height - BubbleSize - BubbleHome)
            : (QuickEdge + _bubbleSpot.X * BubbleRoom.Width, QuickEdge + _bubbleSpot.Y * BubbleRoom.Height);
        ChatBubble.Margin = ChatRing.Margin = new Thickness(Math.Max(0, left), Math.Max(0, top), 0, 0);
    }

    // Chat AI là cửa sổ nổi riêng bên phải; nút tròn là trạng thái thu gọn.
    private void OnOpenChat(object? sender, EventArgs e)
    {
        if (!_isBubbleDragged) // thả chuột sau khi kéo cũng có thể tính là một lần bấm
        {
            OpenChatAsync().FireAndForget();
        }
    }

    private async Task OpenChatAsync()
    {
        if (_isChatOpening || ChatDock.IsVisible)
        {
            return;
        }

        _isChatOpening = true;
        try
        {
            await Task.WhenAll(Motion.RippleAsync(ChatRing), Motion.VanishAsync(ChatBubble));
            if (ChatFloat.Content is null) // mở lần đầu mới tạo, tab không dùng trợ lý thì khỏi tốn bộ nhớ
            {
                var panel = new ChatPanel(ViewModel.Chat);
                panel.CloseRequested += (_, _) => CollapseChat();
                panel.CollapseRequested += (_, _) => CollapseChat();
                ChatFloat.Content = panel;
            }

            ChatBubble.IsVisible = false;
            ChatDock.IsVisible = true;
            Motion.Enter(ChatDock, fromX: 24);
        }
        finally
        {
            _isChatOpening = false;
        }

        ViewModel.Chat.RefreshReadyAsync().FireAndForget();
        ViewModel.Chat.RestoreAsync().FireAndForget();
    }

    private void CollapseChat()
    {
        ChatDock.IsVisible = false;
        ChatBubble.IsVisible = true;
        Motion.Pop(ChatBubble);
    }

    private void HookChatBubble()
    {
        Viewer.SizeChanged += (_, _) => PlaceChatBubble();
#if WINDOWS
        ChatBubble.HandlerChanged += (_, _) =>
        {
            if (ChatBubble.Handler?.PlatformView is not Microsoft.UI.Xaml.UIElement element)
            {
                return;
            }

            element.PointerEntered += (_, _) =>
            {
                if (_bubblePress is null && !_isChatOpening)
                {
                    Motion.Spin(ChatBubble);
                }
            };
            element.PointerPressed += (_, e) =>
            {
                var point = e.GetCurrentPoint(null);
                if (point.Properties.IsLeftButtonPressed && !_isChatOpening)
                {
                    (_bubblePress, _isBubbleDragged) = (new Point(point.Position.X, point.Position.Y), false);
                    element.CapturePointer(e.Pointer);
                    Motion.Resize(ChatBubble, 0.86, 90);
                }
            };
            element.PointerMoved += (_, e) =>
            {
                var now = e.GetCurrentPoint(null).Position;
                DragBubble(new Point(now.X, now.Y));
            };
            element.PointerReleased += (_, e) =>
            {
                DropBubble();
                element.ReleasePointerCapture(e.Pointer);
            };
            element.PointerCaptureLost += (_, _) => DropBubble();
        };
#endif
    }

    private void DragBubble(Point now)
    {
        if (_bubblePress is not { } press || (!_isBubbleDragged && press.Distance(now) < QuickDragThreshold))
        {
            return;
        }

        if (!_isBubbleDragged)
        {
            _isBubbleDragged = true;
            ChatBubble.AbortAnimation("TranslateTo");
            Motion.Resize(ChatBubble, 1, 140);
        }

        // Trong lúc kéo chỉ dịch hình, thả ra mới đổi bố cục.
        var margin = ChatBubble.Margin;
        ChatBubble.TranslationX = Math.Clamp(margin.Left + now.X - press.X, QuickEdge, QuickEdge + BubbleRoom.Width) - margin.Left;
        ChatBubble.TranslationY = Math.Clamp(margin.Top + now.Y - press.Y, QuickEdge, QuickEdge + BubbleRoom.Height) - margin.Top;
    }

    private void DropBubble()
    {
        if (_bubblePress is null)
        {
            return;
        }

        _bubblePress = null;
        if (!_isBubbleDragged)
        {
            Motion.Resize(ChatBubble, 1, 160);
            return;
        }

        var room = BubbleRoom;
        _bubbleSpot = new Point(
            room.Width > 0 ? Math.Clamp((ChatBubble.Margin.Left + ChatBubble.TranslationX - QuickEdge) / room.Width, 0, 1) : 0,
            room.Height > 0 ? Math.Clamp((ChatBubble.Margin.Top + ChatBubble.TranslationY - QuickEdge) / room.Height, 0, 1) : 0);
        Preferences.Default.Set(BubbleSpotXKey, _bubbleSpot.X);
        Preferences.Default.Set(BubbleSpotYKey, _bubbleSpot.Y);
        (ChatBubble.TranslationX, ChatBubble.TranslationY) = (0, 0);
        PlaceChatBubble();
        Dispatcher.Dispatch(() => _isBubbleDragged = false); // sau khi lần bấm lúc thả chuột đã qua
    }
}
