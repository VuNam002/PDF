namespace PdfTricc.CoreMVVM;

/// <summary>Loại thông báo nổi (toast): quyết định biểu tượng, màu và thời gian hiện.</summary>
public enum ToastKind
{
    Default,
    Success,
    Info,
    Warning,
    Error,
}

/// <summary>
/// Thông báo nổi kiểu sonner của React, dùng chung cho mọi màn hình. ViewModel gọi qua <c>Toast</c> của <see cref="BaseViewModel"/>
/// (không cần biết giao diện); gọi được từ luồng nền. Cài đặt nằm ở thư viện UI.
/// </summary>
public interface IToastService
{
    /// <param name="durationMs">Thời gian hiện; null = theo loại (lỗi/cảnh báo lâu hơn).</param>
    /// <param name="actionText">Chữ của nút hành động trên toast; null = không có nút.</param>
    void Show(ToastKind kind, string title, string? description = null, int? durationMs = null, string? actionText = null, Action? action = null);
}

public static class ToastServiceExtensions
{
    public static void Success(this IToastService toast, string title, string? description = null) => toast.Show(ToastKind.Success, title, description);

    public static void Info(this IToastService toast, string title, string? description = null) => toast.Show(ToastKind.Info, title, description);

    public static void Warning(this IToastService toast, string title, string? description = null) => toast.Show(ToastKind.Warning, title, description);

    public static void Error(this IToastService toast, string title, string? description = null) => toast.Show(ToastKind.Error, title, description);
}
