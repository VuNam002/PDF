using PdfTricc.Features.AiChat.Pages;
using PdfTricc.Features.AiChat.Services;
using PdfTricc.UI.Controls;
using PdfTricc.UI.Themes;

namespace PdfTricc.Features.AiChat.Views;

/// <summary>Danh sách hội thoại đã lưu: bấm để mở lại, hoặc xoá.</summary>
internal sealed class ChatHistoryDialog(ChatViewModel viewModel)
{
    public async Task ShowAsync()
    {
        var chats = await viewModel.ListSavedAsync();
        var list = new VerticalStackLayout { Spacing = 2 };
        var empty = Text("Chưa có hội thoại nào được lưu.", 13, ShadToken.MutedForeground);
        empty.IsVisible = chats.Count == 0;
        OverlayHandle? handle = null;
        foreach (var chat in chats)
        {
            list.Add(Row(chat, () =>
            {
                viewModel.Open(chat);
                handle?.Close();
            }, row =>
            {
                viewModel.Delete(chat);
                list.Remove(row);
                empty.IsVisible = list.Count == 0;
            }));
        }

        var body = new Grid { Children = { new ScrollView { Content = list, MaximumHeightRequest = 380 }, empty } };
        handle = ShadDialog.Show(body, "Lịch sử trò chuyện", "Bấm một hội thoại để mở lại và hỏi tiếp. Chỉ lưu trên máy này.", width: 460);
    }

    private static Grid Row(SavedChat chat, Action open, Action<Grid> delete)
    {
        var title = Text(chat.Title(), 14, ShadToken.Foreground);
        var file = chat.File is null ? string.Empty : Path.GetFileName(chat.File) + "  ·  ";
        var about = Text($"{file}{chat.Updated:dd/MM/yyyy HH:mm}  ·  {chat.Turns.Count(t => t.Kind == ChatTurnKind.User)} câu hỏi", 12, ShadToken.MutedForeground);
        var words = new VerticalStackLayout { Spacing = 2, Padding = new Thickness(8), BackgroundColor = Colors.Transparent, Children = { title, about } };
        Shad.OnTap(words, open);

        var remove = new RibbonButton { Icon = LucideIcons.Trash2, WidthRequest = 30, HeightRequest = 30, Padding = 0, VerticalOptions = LayoutOptions.Center };
        ToolTipProperties.SetText(remove, "Xoá hội thoại này");
        var row = new Grid { ColumnDefinitions = [new(GridLength.Star), new(GridLength.Auto)] };
        row.Add(words, 0);
        row.Add(remove, 1);
        remove.Clicked += async (_, _) =>
        {
            if (await ShadDialog.ConfirmAsync("Xoá hội thoại?", $"“{chat.Title()}” sẽ bị xoá hẳn, không lấy lại được.", "Xoá", "Huỷ", destructive: true))
            {
                delete(row);
            }
        };
        return row;
    }

    private static Label Text(string text, double size, ShadToken color)
    {
        var label = new Label { Text = text, FontSize = size, LineBreakMode = LineBreakMode.TailTruncation, MaxLines = 1 };
        label.SetToken(Label.TextColorProperty, color);
        return label;
    }
}
