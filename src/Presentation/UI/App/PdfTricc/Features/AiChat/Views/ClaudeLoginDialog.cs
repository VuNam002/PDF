using Microsoft.Maui.ApplicationModel;
using PdfTricc.Application.Common.Ai;
using PdfTricc.Features.AiChat.Services;
using PdfTricc.Infrastructure.Ai;
using PdfTricc.UI.Controls;
using PdfTricc.UI.Themes;

namespace PdfTricc.Features.AiChat.Views;

/// <summary>Đăng nhập Claude: mở trình duyệt cho người dùng đăng nhập, rồi dán mã về để đổi lấy token.</summary>
public sealed class ClaudeLoginDialog
{
    public Task ShowAsync()
    {
        var url = ClaudeOAuth.BeginLogin(out var verifier, out var state);

        var open = new ShadButton { Text = "1. Mở trang đăng nhập Claude", HorizontalOptions = LayoutOptions.Fill };
        open.Clicked += (_, _) => Browser.Default.OpenAsync(url, BrowserLaunchMode.SystemPreferred).FireAndForget();

        var code = new Input { Placeholder = "2. Dán mã ở đây" };
        var status = new Label { FontSize = 12, LineBreakMode = LineBreakMode.WordWrap };
        status.SetToken(Label.TextColorProperty, ShadToken.MutedForeground);

        var note = new Label
        {
            Text = "Đăng nhập bằng tài khoản Claude (Pro/Max) của bạn ngay trên trình duyệt — app không thấy mật khẩu. Sau khi bấm cho phép, trang sẽ hiện một đoạn mã; chép rồi dán vào ô trên.",
            FontSize = 12,
            LineBreakMode = LineBreakMode.WordWrap,
        };
        note.SetToken(Label.TextColorProperty, ShadToken.MutedForeground);

        var warn = new Label
        {
            Text = "Cách này không chính thức cho ứng dụng bên thứ ba: có thể vi phạm điều khoản của Anthropic và ngừng hoạt động bất cứ lúc nào.",
            FontSize = 12,
            LineBreakMode = LineBreakMode.WordWrap,
        };
        warn.SetToken(Label.TextColorProperty, ShadToken.MutedForeground);

        var body = new Card
        {
            Content = new VerticalStackLayout { Spacing = 10, Children = { note, open, code, warn, status } },
        };

        OverlayHandle? handle = null;
        var finish = new ShadButton { Text = "Hoàn tất" };
        finish.Clicked += async (_, _) =>
        {
            var pasted = (code.Text ?? string.Empty).Trim();
            if (pasted.Length == 0)
            {
                status.Text = "Hãy dán mã trước.";
                return;
            }

            status.Text = "Đang xử lý…";
            try
            {
                var token = await ClaudeOAuth.ExchangeAsync(pasted, verifier, state);
                await AiSettings.SetLoginAsync(AiProvider.Claude, token);
                AiSettings.Provider = AiProvider.Claude;
                AiSettings.RaiseChanged();
                handle?.Close();
            }
            catch (Exception ex)
            {
                status.Text = "⚠ " + ex.Message;
            }
        };

        handle = ShadDialog.Show(body, "Đăng nhập Claude", "Dùng gói Claude Pro/Max thay cho khóa API.", finish, width: 460);
        return Task.CompletedTask;
    }
}
