using PdfTricc.Application.Common.Interfaces;
using PdfTricc.UI.Controls;
using PdfTricc.UI.Themes;

namespace PdfTricc.Features.Editor.Views;

/// <summary>Hộp ghép trang (UC05): ảnh thu nhỏ của file nguồn để chọn trang, và chỗ chèn vào file đang mở.</summary>
internal static class MergePagesDialog
{
    private const string AtStart = "Đầu file";
    private const string AtEnd = "Cuối file";
    private const string AfterPage = "Sau trang số";

    /// <summary>Các trang được chọn và vị trí chèn (chỉ số từ 0); null nếu huỷ.</summary>
    public static async Task<(IReadOnlyList<int> Pages, int Position)?> ShowAsync(IPdfDocument source, int targetPages, int currentPage)
    {
        var done = new TaskCompletionSource<(IReadOnlyList<int>, int)?>();
        OverlayHandle? handle = null;
        var pages = new PdfPagesView { IsThumbnails = true, Columns = 4, ToggleOnClick = true, HeightRequest = 280, Document = source, SelectedPages = [] };
        var count = new Label { FontSize = 13, VerticalOptions = LayoutOptions.Center };
        var all = new ShadButton { Text = "Chọn tất cả", Size = ButtonSize.Sm, Variant = ButtonVariant.Outline };
        var none = new ShadButton { Text = "Bỏ chọn", Size = ButtonSize.Sm, Variant = ButtonVariant.Outline };
        var place = new SegmentedControl { ItemsSource = new[] { AtStart, AfterPage, AtEnd }, SelectedItem = AfterPage };
        var number = new Input { Text = (currentPage + 1).ToString(), WidthRequest = 72, Keyboard = Keyboard.Numeric };
        var error = new Label { Text = $"Nhập số trang từ 1 đến {targetPages}.", FontSize = 13, TextColor = ShadcnColors.Destructive, VerticalOptions = LayoutOptions.Center };
        var cancel = new ShadButton { Text = "Huỷ", Variant = ButtonVariant.Outline };
        var accept = new ShadButton { Text = "Ghép" };

        int? Position() => place.SelectedItem switch
        {
            AtStart => 0,
            AtEnd => targetPages,
            _ => int.TryParse(number.Text, out var n) && n >= 1 && n <= targetPages ? n : null,
        };
        void Refresh()
        {
            count.Text = $"Đã chọn {pages.SelectedPages.Count} / {source.Pages.Count} trang";
            number.IsVisible = Equals(place.SelectedItem, AfterPage);
            error.IsVisible = Position() is null;
            accept.IsEnabled = pages.SelectedPages.Count > 0 && Position() is not null;
        }

        pages.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(PdfPagesView.SelectedPages))
            {
                Refresh();
            }
        };
        place.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(SegmentedControl.SelectedItem))
            {
                Refresh();
            }
        };
        number.TextChanged += (_, _) => Refresh();
        all.Clicked += (_, _) => pages.SelectedPages = [.. Enumerable.Range(0, source.Pages.Count)];
        none.Clicked += (_, _) => pages.SelectedPages = [];
        cancel.Clicked += (_, _) => handle?.Close();
        accept.Clicked += (_, _) =>
        {
            if (pages.SelectedPages.Count > 0 && Position() is { } position)
            {
                done.TrySetResult((pages.SelectedPages, position));
                handle?.Close();
            }
        };
        Refresh();

        var top = new Grid { ColumnDefinitions = [new(GridLength.Star), new(GridLength.Auto), new(GridLength.Auto)], ColumnSpacing = 8 };
        top.Add(count, 0);
        top.Add(all, 1);
        top.Add(none, 2);
        var body = new VerticalStackLayout
        {
            Spacing = 10,
            Children =
            {
                top,
                pages,
                new HorizontalStackLayout
                {
                    Spacing = 10,
                    HeightRequest = 40,
                    Children = { new Label { Text = "Chèn vào", FontSize = 13, VerticalOptions = LayoutOptions.Center }, place, number, error },
                },
            },
        };
        var footer = new HorizontalStackLayout { Spacing = 8, Children = { cancel, accept } };
        handle = ShadDialog.Show(body, "Ghép trang", $"Bấm vào các trang cần lấy từ “{Path.GetFileName(source.Path)}”.", footer, width: 680, dismissOnOutside: false);
        if (handle is null)
        {
            return null;
        }

        handle.Closed += (_, _) => done.TrySetResult(null);
        return await done.Task;
    }
}
