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

    /// <summary>To ra hoặc nhỏ lại tại chỗ.</summary>
    public static void Resize(VisualElement view, double to, uint length, bool isBouncy = false)
    {
        view.AbortAnimation("ScaleTo");
        if (view.Handler is null || !IsOn)
        {
            view.Scale = 1;
            return;
        }

        _ = view.ScaleTo(to, length, isBouncy ? Easing.SpringOut : Easing.CubicOut);
    }

    /// <summary>Các chấm lần lượt nhấp nhô lên xuống, lặp tới khi gọi lại với <paramref name="on"/> là false.</summary>
    public static void Bounce(VisualElement owner, IReadOnlyList<VisualElement> dots, bool on)
    {
        const string name = "Bounce";
        owner.AbortAnimation(name);
        foreach (var dot in dots)
        {
            dot.TranslationY = 0;
        }

        if (!on || owner.Handler is null || !IsOn)
        {
            return;
        }

        var wave = new Animation();
        for (var i = 0; i < dots.Count; i++)
        {
            var dot = dots[i];
            var start = i * 0.15; // chấm sau nhấc lên trễ hơn chấm trước
            wave.Add(start, start + 0.2, new Animation(y => dot.TranslationY = y, 0, -5, Easing.SinOut));
            wave.Add(start + 0.2, start + 0.4, new Animation(y => dot.TranslationY = y, -5, 0, Easing.SinIn));
        }

        wave.Commit(owner, name, length: 1200, repeat: () => true);
    }

    /// <summary>Xoay tròn một vòng tại chỗ. Đang xoay dở thì để xoay nốt.</summary>
    public static void Spin(VisualElement view)
    {
        if (view.Handler is null || !IsOn || view.AnimationIsRunning("RotateTo"))
        {
            return;
        }

        view.Rotation = 0;
        _ = view.RotateTo(360, 600, Easing.CubicInOut);
    }

    /// <summary>Bật ra từ nhỏ tới cỡ thật.</summary>
    public static void Pop(VisualElement view)
    {
        view.AbortAnimation("FadeTo");
        view.Opacity = 1;
        view.Scale = IsOn ? 0.4 : 1;
        Resize(view, 1, 320, isBouncy: true);
    }

    /// <summary>Thu nhỏ rồi mất hẳn.</summary>
    public static async Task VanishAsync(VisualElement view)
    {
        view.AbortAnimation("ScaleTo");
        if (view.Handler is not null && IsOn)
        {
            await Task.WhenAll(view.ScaleTo(0.4, 180, Easing.CubicIn), view.FadeTo(0, 180, Easing.CubicIn));
        }
    }

    /// <summary>Vòng tròn toả ra ngoài rồi tan.</summary>
    public static async Task RippleAsync(VisualElement ring)
    {
        if (ring.Handler is not null && IsOn)
        {
            (ring.Scale, ring.Opacity) = (0.9, 0.7);
            await Task.WhenAll(ring.ScaleTo(1.9, 240, Easing.CubicOut), ring.FadeTo(0, 240, Easing.CubicIn));
        }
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

    /// <summary>Trượt theo chiều dọc tới chỗ mới.</summary>
    public static void Glide(VisualElement view, double toY, bool animate)
    {
        view.AbortAnimation("TranslateTo");
        if (!animate || view.Handler is null || !IsOn)
        {
            view.TranslationY = toY;
            return;
        }

        _ = view.TranslateTo(0, toY, 240, Easing.CubicInOut);
    }

    /// <summary>Hiện dần hoặc mờ dần tại chỗ.</summary>
    public static void Fade(VisualElement view, bool show, bool animate = true)
    {
        view.AbortAnimation("FadeTo");
        if (!animate || view.Handler is null || !IsOn)
        {
            view.Opacity = show ? 1 : 0;
            return;
        }

        _ = view.FadeTo(show ? 1 : 0, 160, Easing.CubicOut);
    }

    /// <summary>Trượt ngang từ chỗ lệch <paramref name="from"/> tới <paramref name="to"/>. false là bị một lần trượt khác thay thế.</summary>
    public static async Task<bool> SlideAsync(VisualElement view, double from, double to = 0)
    {
        view.AbortAnimation("TranslateTo");
        if (view.Handler is null || !IsOn)
        {
            view.TranslationX = to;
            return true;
        }

        view.TranslationX = from;
        return !await view.TranslateTo(to, 0, 240, Easing.CubicOut);
    }

    /// <summary>Trượt từ chỗ lệch về đúng chỗ của nó.</summary>
    public static async Task SettleAsync(VisualElement view, double fromX, double fromY)
    {
        view.AbortAnimation("TranslateTo");
        if (view.Handler is null || !IsOn || (fromX == 0 && fromY == 0))
        {
            (view.TranslationX, view.TranslationY) = (0, 0);
            return;
        }

        (view.TranslationX, view.TranslationY) = (fromX, fromY);
        await view.TranslateTo(0, 0, 240, Easing.CubicOut);
    }

    /// <summary>Nhấc lên khi bắt đầu kéo: to ra và nghiêng nhẹ.</summary>
    public static void Lift(VisualElement view)
    {
        if (IsOn)
        {
            _ = view.ScaleTo(1.06, 140, Easing.CubicOut);
            _ = view.RotateTo(2, 140, Easing.CubicOut);
        }
    }

    /// <summary>Hạ xuống chỗ thả.</summary>
    public static async Task LandAsync(VisualElement view, double toX, double toY)
    {
        if (view.Handler is not null && IsOn)
        {
            await Task.WhenAll(view.TranslateTo(toX, toY, 200, Easing.CubicOut), view.ScaleTo(1, 200, Easing.CubicOut), view.RotateTo(0, 200, Easing.CubicOut));
        }
    }

    /// <summary>Đổi chiều cao dần. false là bị một lần đổi khác thay thế.</summary>
    public static Task<bool> ResizeAsync(VisualElement view, double from, double to)
    {
        const string name = "Resize";
        view.AbortAnimation(name);
        if (view.Handler is null || !IsOn)
        {
            view.HeightRequest = to;
            return Task.FromResult(true);
        }

        var done = new TaskCompletionSource<bool>();
        view.Animate(name, h => view.HeightRequest = h, from, to, length: 240, easing: Easing.CubicOut, finished: (_, cancelled) => done.TrySetResult(!cancelled));
        return done.Task;
    }
}
