using PdfTricc.UI.Themes;

namespace PdfTricc.UI.Controls;

public enum ToastVariant
{
    Default,
    Success,
    Info,
    Warning,
    Error
}

public static class Toaster
{
    private const double Gap = 10;
    private const double Edge = 24;

    /// <summary>Chừa phía trên cho các nút thu nhỏ/phóng to/đóng của cửa sổ (nội dung tràn lên thanh tiêu đề).</summary>
    private const double TopEdge = 44;

    private static readonly List<(OverlayHandle Handle, Border Panel)> Active = [];

    /// <summary>
    /// Thông báo nổi góc trên phải, kiểu sonner của React: biểu tượng màu theo loại, tiêu đề, mô tả, tự tắt, bấm để đóng,
    /// mỗi lần chỉ hiện một thông báo (cái mới thay cái cũ). Gọi được từ luồng nền.
    /// </summary>
    public static void Show(string title, string? description = null, ToastVariant variant = ToastVariant.Default, int? durationMs = null, string? actionText = null, Action? action = null)
    {
        if (!MainThread.IsMainThread)
        {
            MainThread.BeginInvokeOnMainThread(() => Show(title, description, variant, durationMs, actionText, action));
            return;
        }
        foreach (var (old, _) in Active.ToList())
        {
            old.Close();
        }

        OverlayHandle? handle = null;
        var (glyph, accent) = variant switch
        {
            ToastVariant.Success => (ShadIcons.Success, ShadcnColors.AccentEmerald),
            ToastVariant.Info => (ShadIcons.Info, ShadcnColors.AccentSky),
            ToastVariant.Warning => (ShadIcons.Warning, ShadcnColors.AccentAmber),
            ToastVariant.Error => (ShadIcons.Error, ShadcnColors.Destructive),
            _ => (string.Empty, ShadcnColors.AccentSky)
        };

        var text = new VerticalStackLayout { Spacing = 3, VerticalOptions = LayoutOptions.Center };
        text.Children.Add(Shad.Text(title, 14, true));
        if (!string.IsNullOrWhiteSpace(description))
        {
            var detail = Shad.Text(description, 13, false, ShadToken.MutedForeground);
            detail.VerticalTextAlignment = TextAlignment.Start;
            text.Children.Add(detail);
        }

        var grid = new Grid
        {
            ColumnDefinitions = { new ColumnDefinition(GridLength.Auto), new ColumnDefinition(GridLength.Star), new ColumnDefinition(GridLength.Auto) },
            ColumnSpacing = 12
        };
        if (!string.IsNullOrEmpty(glyph))
        {
            var icon = Shad.Icon(glyph, 16);
            icon.TextColor = accent; 
            icon.VerticalOptions = LayoutOptions.Start;
            icon.Margin = new Thickness(0, 1, 0, 0);
            grid.Add(icon, 0);
        }

        grid.Add(text, 1);
        if (!string.IsNullOrWhiteSpace(actionText))
        {
            var button = new ShadButton { Text = actionText, Size = ButtonSize.Sm, VerticalOptions = LayoutOptions.Center };
            button.Clicked += (_, _) =>
            {
                action?.Invoke();
                Dismiss(handle);
            };
            grid.Add(button, 2);
        }

        var panel = Shad.Surface(grid, ShadToken.Popover, 8, new Thickness(16, 14));
        panel.WidthRequest = 380;
        Shad.OnTap(panel, () => Dismiss(handle));

        handle = ShadOverlay.Show(panel, new OverlayOptions { Placement = OverlayPlacement.TopRight, BlockInput = false });
        if (handle is null)
        {
            return;
        }

        Active.Add((handle, panel));
        panel.SizeChanged += (_, _) => Restack();
        handle.Closed += (_, _) =>
        {
            Active.RemoveAll(a => a.Handle == handle);
            Restack();
        };
        Restack();
        _ = CloseLater(handle, durationMs ?? (variant is ToastVariant.Error or ToastVariant.Warning ? 7000 : 4000));
    }

    public static void Success(string title, string? description = null) => Show(title, description, ToastVariant.Success);

    public static void Error(string title, string? description = null) => Show(title, description, ToastVariant.Error);

    public static void Info(string title, string? description = null) => Show(title, description, ToastVariant.Info);

    public static void Warning(string title, string? description = null) => Show(title, description, ToastVariant.Warning);

    /// <summary>Xếp các thông báo đang hiện từ trên xuống, cách nhau theo chiều cao thật của từng cái.</summary>
    private static void Restack()
    {
        var top = TopEdge;
        foreach (var (_, panel) in Active)
        {
            panel.Margin = new Thickness(0, top, Edge, 0);
            top += (panel.Height > 0 ? panel.Height : 64) + Gap;
        }
    }

    private static readonly HashSet<OverlayHandle> Closing = [];

    /// <summary>Đóng có hiệu ứng: trượt sang phải và mờ dần rồi mới gỡ khỏi màn hình (thay vì biến mất đột ngột).</summary>
    private static async void Dismiss(OverlayHandle? handle)
    {
        if (handle is null || !handle.IsOpen || !Closing.Add(handle))
        {
            return;
        }

        try
        {
            var panel = Active.FirstOrDefault(a => a.Handle == handle).Panel;
            if (panel is not null)
            {
                await Task.WhenAll(
                    panel.FadeTo(0, 200, Easing.CubicIn),
                    panel.TranslateTo(48, 0, 220, Easing.CubicIn));
            }
        }
        catch (Exception)
        {
            // hiệu ứng lỗi thì thôi, vẫn đóng bên dưới
        }
        finally
        {
            Closing.Remove(handle);
            handle.Close();
        }
    }

    private static async Task CloseLater(OverlayHandle handle, int durationMs)
    {
        await Task.Delay(durationMs);
        MainThread.BeginInvokeOnMainThread(() => Dismiss(handle));
    }
}
