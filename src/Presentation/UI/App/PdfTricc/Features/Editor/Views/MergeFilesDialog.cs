using PdfTricc.Features.Editor.Services;
using PdfTricc.UI.Controls;
using PdfTricc.UI.Themes;

namespace PdfTricc.Features.Editor.Views;

/// <summary>Chọn nhiều file để ghép cùng lúc thì xếp thứ tự ở đây: Windows không giữ thứ tự bấm chọn.</summary>
internal static class MergeFilesDialog
{
    /// <summary>Các file theo thứ tự ghép; null nếu huỷ.</summary>
    public static async Task<IReadOnlyList<string>?> ShowAsync(IReadOnlyList<string> picked)
    {
        var done = new TaskCompletionSource<IReadOnlyList<string>?>();
        OverlayHandle? handle = null;
        var paths = picked.ToList();
        var list = new VerticalStackLayout { Spacing = 4 };
        var add = new ShadButton { Text = "Thêm file", Variant = ButtonVariant.Outline, Size = ButtonSize.Sm, HorizontalOptions = LayoutOptions.Start };
        var cancel = new ShadButton { Text = "Huỷ", Variant = ButtonVariant.Outline };
        var accept = new ShadButton { Text = "Ghép" };

        void Refresh()
        {
            list.Children.Clear();
            for (var i = 0; i < paths.Count; i++)
            {
                list.Children.Add(Row(i));
            }

            accept.IsEnabled = paths.Count > 0;
        }

        View Row(int index)
        {
            var row = new Grid
            {
                ColumnDefinitions = [new(new GridLength(24)), new(GridLength.Star), new(GridLength.Auto), new(GridLength.Auto), new(GridLength.Auto)],
                ColumnSpacing = 4,
            };
            row.Add(new Label { Text = $"{index + 1}", FontSize = 13, Opacity = 0.7, VerticalOptions = LayoutOptions.Center }, 0);
            var name = new Label { Text = Path.GetFileName(paths[index]), FontSize = 13, LineBreakMode = LineBreakMode.MiddleTruncation, VerticalOptions = LayoutOptions.Center };
            ToolTipProperties.SetText(name, paths[index]);
            row.Add(name, 1);
            row.Add(IconButton(LucideIcons.ArrowUp, "Đưa lên", index > 0, () => Move(index, index - 1)), 2);
            row.Add(IconButton(LucideIcons.ArrowDown, "Đưa xuống", index < paths.Count - 1, () => Move(index, index + 1)), 3);
            row.Add(IconButton(LucideIcons.X, "Bỏ file này", true, () => paths.RemoveAt(index)), 4);
            return row;
        }

        ShadButton IconButton(string icon, string tip, bool enabled, Action action)
        {
            var button = new ShadButton
            {
                Text = icon, FontFamily = ShadTheme.FontIcon, FontSize = 15, Variant = ButtonVariant.Ghost,
                WidthRequest = 32, HeightRequest = 32, MinimumHeightRequest = 32, Padding = 0, IsEnabled = enabled,
            };
            ToolTipProperties.SetText(button, tip);
            button.Clicked += (_, _) =>
            {
                action();
                Refresh();
            };
            return button;
        }

        void Move(int from, int to)
        {
            var path = paths[from];
            paths.RemoveAt(from);
            paths.Insert(to, path);
        }

        add.Clicked += async (_, _) =>
        {
            try
            {
                paths.AddRange(await PdfOpener.PickManyAsync());
                Refresh();
            }
            catch (Exception ex)
            {
                Log.Error(ex, "Không mở được hộp chọn file");
            }
        };
        cancel.Clicked += (_, _) => handle?.Close();
        accept.Clicked += (_, _) =>
        {
            done.TrySetResult(paths);
            handle?.Close();
        };
        Refresh();

        var body = new VerticalStackLayout { Spacing = 10, Children = { new ScrollView { Content = list, MaximumHeightRequest = 320 }, add } };
        var footer = new HorizontalStackLayout { Spacing = 8, Children = { cancel, accept } };
        handle = ShadDialog.Show(body, "Thứ tự ghép", "Các file được ghép vào theo thứ tự từ trên xuống.", footer, width: 560, dismissOnOutside: false);
        if (handle is null)
        {
            return null;
        }

        handle.Closed += (_, _) => done.TrySetResult(null);
        return await done.Task;
    }
}
