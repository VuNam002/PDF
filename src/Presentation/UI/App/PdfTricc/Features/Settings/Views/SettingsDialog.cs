using PdfTricc.Application.Common.Ai;
using PdfTricc.Features.AiChat.Views;
using PdfTricc.UI.Controls;
using PdfTricc.UI.Themes;

namespace PdfTricc.Features.Settings.Views;

/// <summary>Màn con Cài đặt: đổi giao diện sáng/tối, xem phiên bản và mở thư mục nhật ký.</summary>
public sealed class SettingsDialog(IAppInfoService appInfo, LicenseDialog license, IMcpHost mcpHost, PdfTricc.Features.AiChat.Services.ExternalTools external)
{
    // Mỗi chế độ một icon và một màu riêng: mặt trời cam, mặt trăng chàm, màn hình xanh lơ.
    private static readonly (AppTheme Theme, string Icon, Color Color, string Tip)[] Themes =
    [
        (AppTheme.Light, LucideIcons.Sun, ShadcnColors.AccentAmber, "Sáng"),
        (AppTheme.Dark, LucideIcons.Moon, ShadcnColors.AccentIndigo, "Tối"),
        (AppTheme.Unspecified, LucideIcons.Monitor, ShadcnColors.AccentSky, "Theo hệ thống"),
    ];

    public void Show()
    {
        var logs = IconButton(LucideIcons.FolderOpen, ShadcnColors.AccentAmber, "Mở thư mục nhật ký");
        logs.Clicked += (_, _) => appInfo.OpenLogFolder();
        OverlayHandle? handle = null;
        var ai = new ShadButton { Text = "Cấu hình", Size = ButtonSize.Sm, Variant = ButtonVariant.Outline };
        ai.Clicked += (_, _) =>
        {
            handle?.Close();
            new AiSettingsDialog(mcpHost, external).ShowAsync().FireAndForget();
        };
        var activate = new ShadButton { Text = license.Summary, Size = ButtonSize.Sm, Variant = ButtonVariant.Outline };
        activate.Clicked += (_, _) =>
        {
            handle?.Close();
            license.ShowAsync().FireAndForget();
        };
        var body = new Card
        {
            Padding = 0,
            Content = new VerticalStackLayout
            {
                Children =
                {
                    new SettingRow { Title = "Giao diện", Trailing = ThemeButtons() },
                    new Separator(),
                    new SettingRow { Title = "Trợ lý AI", Trailing = ai },
                    new Separator(),
                    new SettingRow { Title = "Bản quyền", Trailing = activate },
                    new Separator(),
                    new SettingRow { Title = "Tác giả", Trailing = new Label { Text = AppConstants.Author, FontFamily = ShadTheme.FontSemibold, FontSize = 14 } },
                    new Separator(),
                    new SettingRow { Title = "Phiên bản", Trailing = new Label { Text = appInfo.Version, FontSize = 14 } },
                    new Separator(),
                    new SettingRow { Title = "Thư mục nhật ký (log)", Trailing = logs },
                },
            },
        };

        var close = new ShadButton { Text = "Đóng" };
        close.Clicked += (_, _) => handle?.Close();
        handle = ShadDialog.Show(body, "Cài đặt", null, close, width: 480);
    }

    // Nút đang chọn có nền xám, các nút còn lại viền mảnh.
    private static HorizontalStackLayout ThemeButtons()
    {
        var bar = new HorizontalStackLayout { Spacing = 8 };
        var buttons = Themes.Select(t => (t.Theme, Button: IconButton(t.Icon, t.Color, t.Tip))).ToList();
        foreach (var (theme, button) in buttons)
        {
            button.Clicked += (_, _) =>
            {
                ThemeSetting.Current = theme;
                Mark();
            };
            bar.Children.Add(button);
        }

        Mark();
        return bar;

        void Mark() => buttons.ForEach(b => b.Button.Variant = b.Theme == ThemeSetting.Current ? ButtonVariant.Secondary : ButtonVariant.Outline);
    }

    private static ShadButton IconButton(string icon, Color color, string tip)
    {
        var button = new ShadButton
        {
            Text = icon,
            FontFamily = ShadTheme.FontIcon,
            FontSize = 17,
            WidthRequest = 40,
            HeightRequest = 36,
            Padding = 0,
            AccentColor = color,
            Variant = ButtonVariant.Outline,
        };
        ToolTipProperties.SetText(button, tip);
        SemanticProperties.SetDescription(button, tip);
        return button;
    }
}
