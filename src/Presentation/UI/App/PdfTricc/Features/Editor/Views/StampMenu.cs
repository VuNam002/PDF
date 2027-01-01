using PdfTricc.Application.Common.Models;
using PdfTricc.Features.Editor.Pages;
using PdfTricc.Features.Editor.Services;
using PdfTricc.UI.Controls;
using PdfTricc.UI.Themes;

namespace PdfTricc.Features.Editor.Views;

/// <summary>Menu của nút Chữ ký/Dấu: lấy từ trang, tạo dấu, quản lý dấu, và các dấu đã lưu hoặc có sẵn hiện bằng hình.</summary>
internal static class StampMenu
{
    private const double Width = 250;
    private const double ThumbWidth = 150;
    private const double ThumbHeight = 34;

    public static void Show(View anchor, EditorPageViewModel viewModel)
    {
        OverlayHandle? menu = null;
        OverlayHandle? side = null;
        var rows = new VerticalStackLayout();
        rows.Children.Add(Row(LucideIcons.CirclePlus, "Tạo dấu mới…", () => Run(viewModel.CreateStampAsync)));
        rows.Children.Add(Row(LucideIcons.Settings, "Quản lý dấu…", () => Run(viewModel.ManageStampsAsync)));
        rows.Children.Add(new Separator { Margin = new Thickness(-4, 4) });
        if (viewModel.Stamps.Stamps.Count > 0)
        {
            rows.Children.Add(Side(LucideIcons.Star, "Dấu đã lưu", () => viewModel.Stamps.Categories
                .Select(c => (c, viewModel.Stamps.Stamps.Where(s => s.Category == c).ToList())).Where(g => g.Item2.Count > 0)));
        }

        rows.Children.Add(Side(LucideIcons.Stamp, "Dấu có sẵn", () => [(string.Empty, [.. CustomStamp.Presets])]));
        rows.Children.Add(new Separator { Margin = new Thickness(-4, 4) });
        rows.Children.Add(Row(LucideIcons.Scan, "Lấy chữ ký, dấu từ trang", () => Run(() =>
        {
            viewModel.ChooseToolCommand.Execute(EditorTool.Signature);
            return Task.CompletedTask;
        })));

        var panel = Shad.Surface(rows, ShadToken.Popover, 8, new Thickness(4));
        panel.WidthRequest = Width;
        menu = ShadOverlay.Show(panel, new OverlayOptions { Anchor = anchor, Placement = OverlayPlacement.Bottom });

        void Run(Func<Task> action)
        {
            side?.Close();
            menu?.Close();
            action().FireAndForget();
        }

        View Side(string icon, string text, Func<IEnumerable<(string Category, List<CustomStamp> Stamps)>> groups)
        {
            Border? row = null;
            return row = Row(icon, text, () =>
            {
                var list = new VerticalStackLayout { Spacing = 2 };
                foreach (var (category, stamps) in groups())
                {
                    if (category.Length > 0)
                    {
                        var title = Shad.Text(category, 12, true, ShadToken.MutedForeground);
                        title.Margin = new Thickness(8, 4, 0, 0);
                        list.Children.Add(title);
                    }

                    foreach (var stamp in stamps)
                    {
                        var item = Shad.HoverRow(Paper(StampPictures.Thumbnail(viewModel.Stamps, stamp, ThumbWidth, stamp.Shape == StampShape.Circle || stamp.IsPicture ? 60 : ThumbHeight)),
                            () => Run(() => viewModel.UseStampAsync(stamp)), new Thickness(4, 3));
                        ToolTipProperties.SetText(item, stamp.Name);
                        SemanticProperties.SetDescription(item, $"Dấu {stamp.Name}");
                        list.Children.Add(item);
                    }
                }

                var panel = Shad.Surface(new ScrollView { Content = list, MaximumHeightRequest = 460 }, ShadToken.Popover, 8, new Thickness(4));
                side = ShadOverlay.Show(panel, new OverlayOptions { Anchor = row, Placement = OverlayPlacement.Right, Offset = 6 });
                if (side is not null)
                {
                    side.Closed += (_, _) => menu?.Close(); // bấm ra ngoài một lần là đóng cả hai
                }
            }, LucideIcons.ChevronRight);
        }
    }

    /// <summary>Dấu đóng lên giấy nên luôn cho xem trên nền trắng, kể cả giao diện tối.</summary>
    public static Border Paper(View content) => new()
    {
        Content = content,
        Padding = new Thickness(8, 4),
        StrokeThickness = 0,
        StrokeShape = new Microsoft.Maui.Controls.Shapes.RoundRectangle { CornerRadius = 4 },
        BackgroundColor = Colors.White,
        InputTransparent = true,
    };

    private static Border Row(string icon, string text, Action run, string? more = null)
    {
        var grid = new Grid { ColumnDefinitions = [new(new GridLength(20)), new(GridLength.Star), new(GridLength.Auto)], ColumnSpacing = 8 };
        grid.Add(Shad.Icon(icon, 15), 0);
        grid.Add(Shad.Text(text, 14), 1);
        if (more is not null)
        {
            grid.Add(Shad.Icon(more, 13, ShadToken.MutedForeground), 2);
        }

        var row = Shad.HoverRow(grid, run, new Thickness(8, 7));
        SemanticProperties.SetDescription(row, text);
        return row;
    }
}
