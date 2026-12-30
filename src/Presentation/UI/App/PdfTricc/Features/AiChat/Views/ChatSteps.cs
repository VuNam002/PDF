using PdfTricc.Features.AiChat.Pages;
using PdfTricc.UI.Controls;
using PdfTricc.UI.Themes;

namespace PdfTricc.Features.AiChat.Views;

/// <summary>Những bước AI vừa làm (đọc trang, tìm chữ…) gom sau nút ba chấm; bấm mới xổ ra. Rê chuột vào thì hiện số bước hoặc bước đang làm.</summary>
internal sealed class ChatSteps : VerticalStackLayout
{
    private readonly List<ChatTurn> _turns = [];
    private readonly Grid _button;
    private readonly VerticalStackLayout _details = new() { Spacing = 4, Padding = new Thickness(0, 0, 0, 4), IsVisible = false };

    public ChatSteps()
    {
        Padding = new Thickness(48, 0, 20, 0); // thẳng hàng với chữ trong bong bóng của trợ lý
        var dots = Shad.Icon(LucideIcons.Ellipsis, 18, ShadToken.MutedForeground);
        dots.HorizontalOptions = LayoutOptions.Start;
        dots.VerticalOptions = LayoutOptions.Center;
        _button = new Grid { WidthRequest = 32, HeightRequest = 22, HorizontalOptions = LayoutOptions.Start, BackgroundColor = Colors.Transparent, Children = { dots } };
        Shad.OnTap(_button, Toggle);
        Shad.OnHover(_button, over => dots.SetToken(Label.TextColorProperty, over ? ShadToken.Foreground : ShadToken.MutedForeground));
        Children.Add(_button);
        Children.Add(_details);
    }

    public void Add(ChatTurn turn)
    {
        _turns.Add(turn);
        var line = Shad.Text(null, 12, false, ShadToken.MutedForeground);
        line.LineBreakMode = LineBreakMode.WordWrap;
        line.SetBinding(Label.TextProperty, new Binding(nameof(ChatTurn.Text), source: turn));
        _details.Children.Add(line);
        turn.PropertyChanged += (_, _) => Update();
        Update();
    }

    internal void Toggle() => _details.IsVisible = !_details.IsVisible;

    private void Update()
    {
        var last = _turns[^1].Text;
        var failed = _turns.Count(turn => turn.Text.StartsWith('✖'));
        ToolTipProperties.SetText(_button, last.StartsWith('✓') || last.StartsWith('✖')
            ? $"Đã làm {_turns.Count} bước" + (failed > 0 ? $", {failed} bước lỗi" : string.Empty)
            : last);
    }
}
