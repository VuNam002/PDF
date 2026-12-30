using Microsoft.Maui.Controls.Shapes;
using PdfTricc.Features.Editor.Services;
using PdfTricc.UI.Controls;
using PdfTricc.UI.Themes;
using Path = System.IO.Path;

namespace PdfTricc.Features.AiChat.Views;

/// <summary>Các file trợ lý AI vừa xuất ra: bấm thẻ để mở file, bấm hình thư mục để xem file nằm ở đâu.</summary>
internal sealed class ChatOutputCards : VerticalStackLayout
{
    private const int MaxCards = 4; // tách ra hàng trăm file thì chỉ hiện vài file đầu

    public ChatOutputCards(IReadOnlyList<string> paths, Func<string, Task> open)
    {
        Spacing = 6;
        Padding = new Thickness(36, 0, 20, 0); // thẳng hàng với bong bóng của trợ lý
        foreach (var path in paths.Take(MaxCards))
        {
            Children.Add(Card(path, open));
        }

        if (paths.Count > MaxCards)
        {
            Children.Add(Shad.HoverRow(Shad.Text($"Xem cả {paths.Count} file trong thư mục", 12, false, ShadToken.MutedForeground), () => ShowFolder(paths[0]), new Thickness(10, 6)));
        }
    }

    private static Border Card(string path, Func<string, Task> open)
    {
        var extension = Path.GetExtension(path).ToLowerInvariant();
        var (icon, kind) = extension switch
        {
            ".pdf" => (AppIcons.Pdf, "PDF"),
            ".docx" => (AppIcons.Word, "Word"),
            ".xlsx" => (AppIcons.Excel, "Excel"),
            ".png" or ".jpg" => (AppIcons.Image, "Ảnh"),
            _ => (AppIcons.Text, "File chữ"),
        };
        var name = Shad.Text(Path.GetFileName(path), 13, true);
        name.LineBreakMode = LineBreakMode.MiddleTruncation;
        name.MaxLines = 1;
        var about = Shad.Text(File.Exists(path) ? $"{kind} · {SizeOf(path)}" : $"{kind} · không còn ở chỗ cũ", 12, false, ShadToken.MutedForeground);
        var words = new VerticalStackLayout { Spacing = 1, VerticalOptions = LayoutOptions.Center, Children = { name, about } };

        var folder = new RibbonButton { Icon = LucideIcons.FolderOpen, WidthRequest = 30, HeightRequest = 30, Padding = 0, VerticalOptions = LayoutOptions.Center };
        ToolTipProperties.SetText(folder, "Mở thư mục chứa file");
        folder.Clicked += (_, _) => ShowFolder(path);

        // Vùng bấm để mở không trùm lên nút thư mục, kẻo bấm nút lại mở luôn file.
        var main = new Grid { ColumnSpacing = 10, BackgroundColor = Colors.Transparent, ColumnDefinitions = [new(GridLength.Auto), new(GridLength.Star)] };
        main.Add(new Image { Source = icon, WidthRequest = 30, HeightRequest = 30, VerticalOptions = LayoutOptions.Center }, 0);
        main.Add(words, 1);
        Shad.OnTap(main, () => open(path).FireAndForget());
        ToolTipProperties.SetText(main, $"Bấm để mở\n{path}");

        var row = new Grid { ColumnSpacing = 6, ColumnDefinitions = [new(GridLength.Star), new(GridLength.Auto)] };
        row.Add(main, 0);
        row.Add(folder, 1);
        var card = new Border { Content = row, Padding = new Thickness(10, 8, 6, 8), StrokeThickness = ShadTheme.Hairline, StrokeShape = new RoundRectangle { CornerRadius = 10 } };
        card.SetToken(BackgroundColorProperty, ShadToken.Background);
        card.SetTokenBrush(Border.StrokeProperty, ShadToken.Border);
        Shad.OnHover(main, over => card.SetToken(BackgroundColorProperty, over ? ShadToken.Hover : ShadToken.Background));
        return card;
    }

    private static string SizeOf(string path) => new FileInfo(path).Length switch
    {
        < 1024 * 1024 and var bytes => $"{Math.Max(1, bytes / 1024)} KB",
        var bytes => $"{bytes / 1024.0 / 1024:0.#} MB",
    };

    private static void ShowFolder(string path)
    {
        if (File.Exists(path))
        {
            PdfExporter.ShowInFolder(path);
        }
        else
        {
            Toaster.Info("Không tìm thấy file", "File đã bị xoá, đổi tên hoặc chuyển chỗ.");
        }
    }
}
