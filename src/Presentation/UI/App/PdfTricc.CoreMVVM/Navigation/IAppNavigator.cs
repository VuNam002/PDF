namespace PdfTricc.CoreMVVM;

public interface IAppNavigator
{
    /// <summary>Thông báo nổi dùng chung (xem <see cref="IToastService"/>).</summary>
    IToastService Toast { get; }

    Task ShowAlertAsync(string title, string message, string close = "OK", MessageKind kind = MessageKind.Info);

    Task<bool> ConfirmAsync(string title, string message, string accept = "OK", string cancel = "Huỷ", bool destructive = false, MessageKind kind = MessageKind.Info);

    /// <summary>Hỏi khi có thay đổi chưa lưu: true = Lưu, false = Không lưu, null = Huỷ.</summary>
    Task<bool?> AskSaveAsync(string title, string message);

    /// <summary>Hỏi chọn một trong hai cách: true = cách thứ nhất, false = cách thứ hai, null = bỏ qua.</summary>
    Task<bool?> ChooseAsync(string title, string message, string first, string second, string cancel = "Huỷ", MessageKind kind = MessageKind.Info);

    /// <summary>Hỏi mật khẩu; null khi người dùng huỷ. <paramref name="error"/> là lỗi của lần nhập trước (nếu có).</summary>
    Task<string?> PromptPasswordAsync(string title, string message, string? error = null);
}
