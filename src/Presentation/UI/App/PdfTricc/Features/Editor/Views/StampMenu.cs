using Microsoft.Maui.Controls.Shapes;
using PdfTricc.Features.Editor.Pages;
using PdfTricc.Features.Editor.Services;
using PdfTricc.UI.Controls;
using PdfTricc.UI.Themes;

namespace PdfTricc.Features.Editor.Views;

/// <summary>Menu của nút Chữ ký/Dấu: chọn ảnh trên máy, lấy từ trang, và các chữ ký, dấu đã lưu hiện bằng hình.</summary>
internal static class StampMenu
{
    private const int ThumbPixels = 300;

    public static void Show(View anchor, EditorPageViewModel viewModel)
    {
        OverlayHandle? menu = null;
        var rows = new VerticalStackLayout();
        rows.Children.Add(Row(LucideIcons.ImagePlus, "Chọn ảnh từ máy…", () => Run(viewModel.ImportStampAsync)));
        rows.Children.Add(Row(LucideIcons.Scan, "Lấy từ trang đang mở", () => Run(() =>
        {
            viewModel.ChooseToolCommand.Execute(EditorTool.Signature);
            return Task.CompletedTask;
        })));

        if (SavedStamps.Files is { Count: > 0 } files)
        {
            rows.Children.Add(new Separator { Margin = new Thickness(-4, 4) });
            var title = Shad.Text("Đã lưu", 12, true, ShadToken.MutedForeground);
            title.Margin = new Thickness(8, 2);
            rows.Children.Add(title);

            var saved = new VerticalStackLayout { Spacing = 2 };
            var thumbs = new List<(Image Image, string File)>();
            foreach (var file in files)
            {
                var image = new Image { Aspect = Aspect.AspectFit, WidthRequest = 160, HeightRequest = 52, InputTransparent = true };
                thumbs.Add((image, file));
                saved.Children.Add(SavedRow(image, () => Run(() => viewModel.UseStampAsync(file)), () => Run(() => viewModel.DeleteStampAsync(file))));
            }

            rows.Children.Add(new ScrollView { Content = saved, MaximumHeightRequest = 300 });
            LoadAsync(thumbs).FireAndForget();
        }

        var panel = Shad.Surface(rows, ShadToken.Popover, 8, new Thickness(4));
        panel.WidthRequest = 250;
        menu = ShadOverlay.Show(panel, new OverlayOptions { Anchor = anchor, Placement = OverlayPlacement.Bottom, Offset = 4 });

        void Run(Func<Task> action)
        {
            menu?.Close();
            action().FireAndForget();
        }
    }

    // Lần lượt từng hình, đọc ở cỡ nhỏ cho nhẹ bộ nhớ. File hỏng thì để trống, vẫn xoá được.
    private static async Task LoadAsync(IReadOnlyList<(Image Image, string File)> thumbs)
    {
        foreach (var (image, file) in thumbs)
        {
            try
            {
                var png = await ImageFiles.ToPngAsync(await ImageFiles.LoadAsync(file, ThumbPixels));
                image.Source = ImageSource.FromStream(() => new MemoryStream(png));
            }
            catch (Exception ex)
            {
                Log.Warning(ex, "Không đọc được chữ ký, dấu đã lưu");
            }
        }
    }

    private static Grid SavedRow(Image image, Action use, Action delete)
    {
        // Đặt lên giấy nên luôn cho xem trên nền trắng, kể cả giao diện tối.
        var paper = new Border
        {
            Content = image, Padding = new Thickness(8, 4), StrokeThickness = 0, StrokeShape = new RoundRectangle { CornerRadius = 4 }, BackgroundColor = Colors.White, InputTransparent = true,
        };
        var pick = Shad.HoverRow(paper, use, new Thickness(4, 3));
        SemanticProperties.SetDescription(pick, "Dùng chữ ký, dấu đã lưu");
        var remove = new ShadButton
        {
            Text = LucideIcons.X, FontFamily = ShadTheme.FontIcon, FontSize = 14, Variant = ButtonVariant.Ghost,
            WidthRequest = 30, HeightRequest = 30, MinimumHeightRequest = 30, Padding = 0, VerticalOptions = LayoutOptions.Center,
        };
        ToolTipProperties.SetText(remove, "Xoá khỏi danh sách đã lưu");
        SemanticProperties.SetDescription(remove, "Xoá khỏi danh sách đã lưu");
        remove.Clicked += (_, _) => delete();
        var row = new Grid { ColumnDefinitions = [new(GridLength.Star), new(GridLength.Auto)], ColumnSpacing = 4 };
        row.Add(pick, 0);
        row.Add(remove, 1);
        return row;
    }

    private static Border Row(string icon, string text, Action run)
    {
        var grid = new Grid { ColumnDefinitions = [new(new GridLength(20)), new(GridLength.Star)], ColumnSpacing = 8 };
        grid.Add(Shad.Icon(icon, 15), 0);
        grid.Add(Shad.Text(text, 14), 1);
        var row = Shad.HoverRow(grid, run, new Thickness(8, 7));
        SemanticProperties.SetDescription(row, text);
        return row;
    }
}
