using PdfTricc.CoreMVVM;

namespace PdfTricc.UI.Controls;

/// <summary>Cài đặt <see cref="IToastService"/> bằng <see cref="Toaster"/>. Đăng ký một lần trong DI, dùng cho cả ứng dụng.</summary>
public sealed class ToastService : IToastService
{
    public void Show(ToastKind kind, string title, string? description = null, int? durationMs = null, string? actionText = null, Action? action = null)
    {
        var variant = kind switch
        {
            ToastKind.Success => ToastVariant.Success,
            ToastKind.Info => ToastVariant.Info,
            ToastKind.Warning => ToastVariant.Warning,
            ToastKind.Error => ToastVariant.Error,
            _ => ToastVariant.Default,
        };
        Toaster.Show(title, description, variant, durationMs, actionText, action);
    }
}
