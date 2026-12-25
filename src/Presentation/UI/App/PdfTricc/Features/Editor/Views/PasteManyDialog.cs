using PdfTricc.Application.Common.Models;
using PdfTricc.UI.Controls;
using PdfTricc.UI.Themes;

namespace PdfTricc.Features.Editor.Views;

/// <summary>Hỏi các trang cần dán, ví dụ "2-5, 8" (UC04).</summary>
internal static class PasteManyDialog
{
    public static async Task<IReadOnlyList<int>?> ShowAsync(int pageCount)
    {
        var done = new TaskCompletionSource<IReadOnlyList<int>?>();
        OverlayHandle? handle = null;
        var input = new Input { Placeholder = "2-5, 8" };
        var error = new Label { Text = $"Nhập số trang từ 1 đến {pageCount}, ví dụ 2-5, 8.", FontSize = 13, TextColor = ShadcnColors.Destructive, Opacity = 0 };
        var cancel = new ShadButton { Text = "Huỷ", Variant = ButtonVariant.Outline };
        var accept = new ShadButton { Text = "Dán", IsEnabled = false };
        void Accept()
        {
            if (PageList.Parse(input.Text, pageCount) is { } pages)
            {
                done.TrySetResult(pages);
                handle?.Close();
            }
        }

        input.TextChanged += (_, _) =>
        {
            var pages = PageList.Parse(input.Text, pageCount);
            accept.IsEnabled = pages is not null;
            accept.Text = pages is null ? "Dán" : $"Dán vào {pages.Count} trang";
            error.Opacity = pages is null && !string.IsNullOrWhiteSpace(input.Text) ? 1 : 0;
        };
        input.Completed += (_, _) => Accept();
        accept.Clicked += (_, _) => Accept();
        cancel.Clicked += (_, _) => handle?.Close();
        input.Loaded += (_, _) => input.Focus();
        handle = ShadDialog.Show(
            new VerticalStackLayout { Spacing = 8, Children = { input, error } },
            "Dán vào nhiều trang",
            $"File có {pageCount} trang. Nội dung được đặt cùng một vị trí trên mỗi trang, theo chỗ bạn vừa đặt.",
            new HorizontalStackLayout { Spacing = 8, Children = { cancel, accept } }, width: 440, dismissOnOutside: false);
        if (handle is null)
        {
            return null;
        }

        handle.Closed += (_, _) => done.TrySetResult(null);
        return await done.Task;
    }
}
