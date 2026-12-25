namespace PdfTricc.UI.Controls;

/// <summary>Chuyển động ngắn dùng chung. Người dùng tắt hiệu ứng trong Windows thì mọi thứ hiện ngay.</summary>
public static class Motion
{
#if WINDOWS
    private static readonly global::Windows.UI.ViewManagement.UISettings Settings = new();

    private static bool IsOn => Settings.AnimationsEnabled;
#else
    private static bool IsOn => true;
#endif

    /// <summary>Nút lún nhẹ khi đang bấm.</summary>
    public static void Press(VisualElement view, bool down)
    {
        view.AbortAnimation("ScaleTo");
        var to = down ? 0.95 : 1;
        if (view.Handler is null || !IsOn)
        {
            view.Scale = 1;
            return;
        }

        _ = view.ScaleTo(to, down ? 70u : 160u, Easing.CubicOut);
    }

    /// <summary>Hiện dần, trượt nhẹ tới chỗ của nó.</summary>
    public static void Enter(VisualElement view, double fromX = 0, double fromY = 0)
    {
        Reset(view);
        if (view.Handler is null || !IsOn)
        {
            return;
        }

        (view.Opacity, view.TranslationX, view.TranslationY) = (0, fromX, fromY);
        _ = view.FadeTo(1, 160, Easing.CubicOut);
        _ = view.TranslateTo(0, 0, 200, Easing.CubicOut);
    }

    /// <summary>Dừng hiệu ứng dở dang và về trạng thái bình thường.</summary>
    public static void Reset(VisualElement view)
    {
        view.AbortAnimation("FadeTo");
        view.AbortAnimation("TranslateTo");
        (view.Opacity, view.TranslationX, view.TranslationY) = (1, 0, 0);
    }

    /// <summary>Vạch dưới tên thẻ mở ra từ giữa, hoặc thu lại.</summary>
    public static void Stretch(VisualElement line, bool open)
    {
        line.AbortAnimation("ScaleXTo");
        if (line.Handler is null || !IsOn)
        {
            line.ScaleX = open ? 1 : 0;
            return;
        }

        _ = line.ScaleXTo(open ? 1 : 0, 180, Easing.CubicOut);
    }
}
