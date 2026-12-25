using System.ComponentModel;
using PdfTricc.UI.Controls;
using PdfTricc.UI.Themes;

namespace PdfTricc.Features.Settings.Pages;

public partial class SettingsPage : BaseView
{
    // Mỗi chế độ một icon và một màu riêng: mặt trời cam, mặt trăng chàm, màn hình xanh lơ.
    private static readonly (string Theme, string Icon, Color Color, string Tip)[] Options =
    [
        (SettingsPageViewModel.Light, LucideIcons.Sun, ShadcnColors.AccentAmber, "Sáng"),
        (SettingsPageViewModel.Dark, LucideIcons.Moon, ShadcnColors.AccentIndigo, "Tối"),
        (SettingsPageViewModel.System, LucideIcons.Monitor, ShadcnColors.AccentSky, "Theo hệ thống"),
    ];

    private readonly SettingsPageViewModel _viewModel;

    public SettingsPage(SettingsPageViewModel viewModel)
    {
        InitializeComponent();
        BindingContext = _viewModel = viewModel;
        _viewModel.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(SettingsPageViewModel.SelectedTheme))
            {
                BuildThemeButtons();
            }
        };
        BuildThemeButtons();
        LogFolderButton.Text = LucideIcons.FolderOpen;
        LogFolderButton.FontFamily = ShadTheme.FontIcon;
        LogFolderButton.FontSize = 16;
        LogFolderButton.AccentColor = ShadcnColors.AccentAmber;
        ToolTipProperties.SetText(LogFolderButton, "Mở thư mục nhật ký");
    }

    /// <summary>Ba nút icon (mặt trời, mặt trăng, màn hình), mỗi nút một màu; nút đang chọn có nền xám, các nút còn lại viền mảnh.</summary>
    private void BuildThemeButtons()
    {
        ThemeBar.Children.Clear();
        foreach (var (theme, icon, color, tip) in Options)
        {
            var button = new ShadButton
            {
                Text = icon,
                FontFamily = ShadTheme.FontIcon,
                FontSize = 18,
                WidthRequest = 40,
                HeightRequest = 36,
                Padding = new Thickness(0),
                AccentColor = color,
                Variant = theme == _viewModel.SelectedTheme ? ButtonVariant.Secondary : ButtonVariant.Outline,
                Command = _viewModel.SelectThemeCommand,
                CommandParameter = theme,
            };
            ToolTipProperties.SetText(button, tip);
            ThemeBar.Children.Add(button);
        }
    }
}
