using Microsoft.Maui.ApplicationModel;
using PdfTricc.Application.Common.Ai;
using PdfTricc.Features.AiChat.Services;
using PdfTricc.Infrastructure.Ai;
using PdfTricc.UI.Controls;
using PdfTricc.UI.Themes;

namespace PdfTricc.Features.AiChat.Views;

/// <summary>Đăng nhập ChatGPT hoặc Google (Gemini) qua trình duyệt rồi tự nhận mã về (loopback). Thử nghiệm.</summary>
public sealed class ProviderLoginDialog(AiProvider provider)
{
    public Task ShowAsync()
    {
        var name = provider == AiProvider.OpenAi ? "ChatGPT" : "Google (Gemini)";

        var status = new Label { FontSize = 12, LineBreakMode = LineBreakMode.WordWrap };
        status.SetToken(Label.TextColorProperty, ShadToken.MutedForeground);

        var note = new Label
        {
            Text = $"Bấm nút dưới để mở trình duyệt đăng nhập {name}. Sau khi bạn cho phép, cửa sổ sẽ tự nhận kết quả — quay lại đây là xong. App không thấy mật khẩu của bạn.",
            FontSize = 12,
            LineBreakMode = LineBreakMode.WordWrap,
        };
        note.SetToken(Label.TextColorProperty, ShadToken.MutedForeground);

        var warn = new Label
        {
            Text = "Cách này không chính thức (bắt chước CLI của hãng), đang thử nghiệm: có thể lỗi hoặc bị chặn. Nếu lỗi, hãy gửi lại nội dung báo lỗi.",
            FontSize = 12,
            LineBreakMode = LineBreakMode.WordWrap,
        };
        warn.SetToken(Label.TextColorProperty, ShadToken.MutedForeground);

        var start = new ShadButton { Text = $"Mở trình duyệt đăng nhập {name}", HorizontalOptions = LayoutOptions.Fill };

        var body = new Card { Content = new VerticalStackLayout { Spacing = 10, Children = { note, start, warn, status } } };

        OverlayHandle? handle = null;
        var cancel = new CancellationTokenSource();
        start.Clicked += async (_, _) =>
        {
            status.Text = "Đang chờ bạn đăng nhập trên trình duyệt…";
            try
            {
                Task Open(string url) => Browser.Default.OpenAsync(url, BrowserLaunchMode.SystemPreferred);
                var tokens = provider == AiProvider.OpenAi
                    ? await OpenAiOAuth.LoginAsync(Open, cancel.Token)
                    : await GoogleOAuth.LoginAsync(Open, cancel.Token);
                await AiSettings.SetLoginAsync(provider, tokens);
                AiSettings.Provider = provider;
                AiSettings.RaiseChanged();
                handle?.Close();
            }
            catch (Exception ex)
            {
                status.Text = "⚠ " + ex.Message;
            }
        };

        var close = new ShadButton { Text = "Đóng", Variant = ButtonVariant.Outline };
        close.Clicked += (_, _) =>
        {
            cancel.Cancel();
            handle?.Close();
        };

        handle = ShadDialog.Show(body, $"Đăng nhập {name}", "Đăng nhập bằng tài khoản của bạn thay cho khóa API.", close, width: 460);
        return Task.CompletedTask;
    }
}
