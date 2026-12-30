using PdfTricc.Application.Common.Ai;
using PdfTricc.Features.AiChat.Services;
using PdfTricc.Infrastructure.Ai.ClaudeCode;
using PdfTricc.UI.Controls;
using PdfTricc.UI.Themes;

namespace PdfTricc.Features.AiChat.Views;

/// <summary>Đăng nhập Claude Code: chính Claude Code mở trang đăng nhập và giữ tài khoản, app không thấy gì.</summary>
public sealed class ClaudeCodeLoginDialog
{
    public Task ShowAsync()
    {
        var note = Muted("Trình duyệt sẽ mở trang đăng nhập Claude. Cho phép xong, nếu trang hiện một đoạn mã thì chép rồi dán vào ô dưới; không hiện mã thì chỉ cần chờ.");
        var status = Muted("Đang mở trang đăng nhập…");
        var open = new ShadButton { Text = "Mở lại trang đăng nhập", Variant = ButtonVariant.Outline, IsVisible = false, HorizontalOptions = LayoutOptions.Fill };
        var code = new Input { Placeholder = "Dán mã ở đây (nếu có)" };
        var send = new ShadButton { Text = "Gửi mã" };
        var body = new Card { Content = new VerticalStackLayout { Spacing = 10, Children = { note, open, code, status } } };

        string? page = null;
        Action<string>? sendCode = null;
        var cancel = new CancellationTokenSource();
        open.Clicked += (_, _) => Browser.Default.OpenAsync(page!, BrowserLaunchMode.SystemPreferred).FireAndForget();
        send.Clicked += (_, _) =>
        {
            if (code.Text?.Trim() is { Length: > 0 } pasted)
            {
                status.Text = "Đang kiểm tra mã…";
                sendCode?.Invoke(pasted);
            }
            else
            {
                status.Text = "Hãy dán mã trước.";
            }
        };

        var handle = ShadDialog.Show(body, "Đăng nhập Claude Code", "Dùng gói Claude của bạn, không cần khóa API.", send, width: 460);
        if (handle is null)
        {
            return Task.CompletedTask;
        }

        handle.Closed += (_, _) => cancel.Cancel();
        SignInAsync().FireAndForget();
        return Task.CompletedTask;

        async Task SignInAsync()
        {
            try
            {
                var done = await ClaudeCodeCli.SignInAsync(
                    url => MainThread.BeginInvokeOnMainThread(() =>
                    {
                        page = url;
                        open.IsVisible = true;
                        status.Text = "Đang chờ bạn đăng nhập trên trình duyệt…";
                    }),
                    () => MainThread.BeginInvokeOnMainThread(() => status.Text = "Mã chưa đủ. Hãy chép lại toàn bộ mã trên trang web."),
                    writer => sendCode = writer,
                    cancel.Token);
                if (!done)
                {
                    status.Text = "⚠ Chưa đăng nhập được. Đóng cửa sổ này rồi thử lại.";
                    return;
                }

                AiSettings.Provider = AiProvider.ClaudeCode;
                AiSettings.Model = AiSettings.DefaultModel(AiProvider.ClaudeCode);
                AiSettings.RaiseChanged();
                handle.Close();
            }
            catch (OperationCanceledException)
            {
                // người dùng đóng cửa sổ
            }
            catch (ChatModelException error)
            {
                status.Text = "⚠ " + error.Message;
            }
        }
    }

    private static Label Muted(string text)
    {
        var label = new Label { Text = text, FontSize = 12, LineBreakMode = LineBreakMode.WordWrap };
        label.SetToken(Label.TextColorProperty, ShadToken.MutedForeground);
        return label;
    }
}
