using PdfTricc.Application.Common.Ai;
using PdfTricc.Features.AiChat.Services;
using PdfTricc.Infrastructure.Ai.Antigravity;
using PdfTricc.UI.Controls;
using PdfTricc.UI.Themes;

namespace PdfTricc.Features.AiChat.Views;

/// <summary>Đăng nhập Google cho Gemini: chính Antigravity mở trình duyệt, nhận kết quả và giữ tài khoản, app không thấy gì.</summary>
public sealed class AntigravityLoginDialog(bool otherAccount)
{
    public Task ShowAsync()
    {
        var status = new Label
        {
            Text = otherAccount
                ? "Bấm nút dưới sẽ đăng xuất tài khoản Google hiện tại khỏi Antigravity (các phần mềm khác dùng Antigravity cũng bị đổi theo), rồi mở trình duyệt để bạn chọn tài khoản khác."
                : "Bấm nút dưới, trình duyệt sẽ mở trang đăng nhập Google. Cho phép xong thì quay lại đây, app tự nhận kết quả.",
            FontSize = 12,
            LineBreakMode = LineBreakMode.WordWrap,
        };
        status.SetToken(Label.TextColorProperty, ShadToken.MutedForeground);
        var body = new Card { Content = status };
        var start = new ShadButton { Text = otherAccount ? "Đổi tài khoản" : "Đăng nhập Google" };
        var cancel = new CancellationTokenSource();
        if (ShadDialog.Show(body, "Đăng nhập Google", "Dùng Gemini qua Antigravity, không cần khóa API.", start, width: 460) is not { } handle)
        {
            return Task.CompletedTask;
        }

        handle.Closed += (_, _) => cancel.Cancel();
        start.Clicked += async (_, _) =>
        {
            start.IsEnabled = false;
            status.Text = "Đang chờ bạn đăng nhập trên trình duyệt…";
            try
            {
                if (await AntigravityCli.SignInAsync(otherAccount, cancel.Token))
                {
                    AiSettings.Provider = AiProvider.Antigravity;
                    AiSettings.Model = AiSettings.AutoModel;
                    AiSettings.RaiseChanged();
                    handle.Close();
                    return;
                }

                status.Text = "⚠ Google chưa xác nhận đăng nhập. Bấm lại để thử lần nữa.";
            }
            catch (OperationCanceledException)
            {
                // người dùng đóng cửa sổ
            }
            catch (ChatModelException error)
            {
                status.Text = "⚠ " + error.Message;
            }

            start.IsEnabled = true;
        };
        return Task.CompletedTask;
    }
}
