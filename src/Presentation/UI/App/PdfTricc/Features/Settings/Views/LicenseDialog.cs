using PdfTricc.Application.Common.Interfaces;
using PdfTricc.UI.Controls;
using PdfTricc.UI.Themes;

namespace PdfTricc.Features.Settings.Views;

/// <summary>Hộp Kích hoạt: đưa mã máy cho khách gửi đi, nhận mã kích hoạt. Cũng là chỗ chặn các chức năng khi hết hạn.</summary>
public sealed class LicenseDialog(ILicenseService license, IToastService toast)
{
    /// <summary>Tình trạng bản quyền, viết ngắn để đặt cạnh nút.</summary>
    public string Summary => license.State switch
    {
        { Kind: LicenseKind.Trial, DaysLeft: var days } => $"Còn {days} ngày dùng thử",
        { Kind: LicenseKind.Licensed, Until: { } day } => $"Dùng tới {day:dd/MM/yyyy}",
        { Kind: LicenseKind.Licensed } => "Đã kích hoạt vĩnh viễn",
        { Until: { } day } => $"Đã hết hạn từ {day.AddDays(1):dd/MM/yyyy}",
        _ => "Đã hết hạn dùng thử",
    };

    /// <summary>true là được dùng. Hết hạn thì mở hộp Kích hoạt; kích hoạt xong ngay lúc đó cũng là true.</summary>
    public async Task<bool> AllowAsync()
    {
        if (!license.CanUse)
        {
            await ShowAsync();
        }

        return license.CanUse;
    }

    public async Task ShowAsync()
    {
        var done = new TaskCompletionSource();
        OverlayHandle? handle = null;
        var input = new Input { Placeholder = "Dán mã kích hoạt vào đây", HeightRequest = 36 };
        var error = new Label { FontSize = 13, TextColor = ShadcnColors.Destructive, IsVisible = false };
        var body = new VerticalStackLayout
        {
            Spacing = 8,
            Padding = new Thickness(0, 0, 0, 8), // không có thì viền dưới ô nhập bị cắt
            Children = { Text("Mã máy, gửi cho tác giả để nhận mã kích hoạt", 13, ShadTheme.FontRegular, ShadToken.MutedForeground), MachineRow(), input, error },
        };
        var accept = new ShadButton { Text = "Kích hoạt", IsEnabled = false };
        var close = new ShadButton { Text = "Đóng", Variant = ButtonVariant.Outline };
        input.TextChanged += (_, e) =>
        {
            accept.IsEnabled = !string.IsNullOrWhiteSpace(e.NewTextValue);
            error.IsVisible = false;
        };

        void Activate()
        {
            if (string.IsNullOrWhiteSpace(input.Text))
            {
                return;
            }

            var result = license.Activate(input.Text);
            if (result == ActivationResult.Success)
            {
                handle?.Close();
                toast.Success("Đã kích hoạt", Summary);
                return;
            }

            error.Text = result switch
            {
                ActivationResult.OtherMachine => "Mã này cấp cho máy khác. Hãy gửi mã máy ở trên để nhận mã đúng.",
                ActivationResult.Expired => "Mã này đã hết hạn.",
                _ => "Mã không đúng. Hãy chép lại đủ cả mã.",
            };
            error.IsVisible = true;
        }

        input.Completed += (_, _) => Activate();
        accept.Clicked += (_, _) => Activate();
        close.Clicked += (_, _) => handle?.Close();

        var message = license.CanUse ? Summary : $"{Summary}. Chỉ còn xem và in.";
        handle = ShadDialog.ShowMessage("Kích hoạt phần mềm", message, AppNavigator.IconFor(MessageKind.License), body, accept, close);
        if (handle is null)
        {
            return;
        }

        handle.Closed += (_, _) => done.TrySetResult();
        input.Loaded += (_, _) => input.Focus();
        await done.Task;
    }

    private View MachineRow()
    {
        var code = Text(license.MachineCode, 16, ShadTheme.FontSemibold, ShadToken.Foreground);
        var copy = new ShadButton { Text = LucideIcons.Copy, FontFamily = ShadTheme.FontIcon, FontSize = 16, Variant = ButtonVariant.Ghost, Size = ButtonSize.Icon };
        ToolTipProperties.SetText(copy, "Chép mã máy");
        SemanticProperties.SetDescription(copy, "Chép mã máy");
        copy.Clicked += async (_, _) =>
        {
            await Clipboard.Default.SetTextAsync(license.MachineCode);
            copy.Text = LucideIcons.Check;
            await Task.Delay(1500);
            copy.Text = LucideIcons.Copy;
        };
        var row = new Grid { ColumnDefinitions = [new ColumnDefinition(GridLength.Star), new ColumnDefinition(GridLength.Auto)] };
        row.Add(code);
        row.Add(copy, 1);
        var box = new Border { Content = row, HeightRequest = 40, Padding = new Thickness(12, 0, 2, 0), StrokeThickness = 0, StrokeShape = new Microsoft.Maui.Controls.Shapes.RoundRectangle { CornerRadius = 6 } };
        box.SetToken(VisualElement.BackgroundColorProperty, ShadToken.Muted);
        return box;
    }

    private static Label Text(string text, double size, string font, ShadToken color)
    {
        var label = new Label { Text = text, FontSize = size, FontFamily = font, VerticalOptions = LayoutOptions.Center };
        label.SetToken(Label.TextColorProperty, color);
        return label;
    }
}
