using PdfTricc.Features.AiChat.Pages;
using PdfTricc.UI.Controls;
using PdfTricc.UI.Themes;

namespace PdfTricc.Features.AiChat.Views;

/// <summary>Những bước AI vừa làm (đọc trang, tìm chữ…) gom sau nút ba chấm; bấm mới xổ ra. AI còn đang làm thì ba chấm nhấp nhô. Rê chuột vào thì hiện số bước hoặc bước đang làm.</summary>
internal sealed class ChatSteps : VerticalStackLayout
{
    private readonly List<ChatTurn> _turns = [];
    private readonly Grid _button;
    private readonly BoxView[] _dots = [Dot(), Dot(), Dot()];
    private bool _isRunning;
    private readonly VerticalStackLayout _details = new() { Spacing = 4, Padding = new Thickness(0, 0, 0, 4), IsVisible = false };

    public ChatSteps()
    {
        Padding = new Thickness(48, 0, 20, 0); // thẳng hàng với chữ trong bong bóng của trợ lý
        var dots = new HorizontalStackLayout { Spacing = 4, InputTransparent = true, HorizontalOptions = LayoutOptions.Start, VerticalOptions = LayoutOptions.Center };
        foreach (var dot in _dots)
        {
            dots.Children.Add(dot);
        }

        _button = new Grid { WidthRequest = 32, HeightRequest = 22, HorizontalOptions = LayoutOptions.Start, BackgroundColor = Colors.Transparent, Children = { dots } };
        Shad.OnTap(_button, Toggle);
        Shad.OnHover(_button, over =>
        {
            foreach (var dot in _dots)
            {
                dot.SetToken(BoxView.ColorProperty, over ? ShadToken.Foreground : ShadToken.MutedForeground);
            }
        });
        Loaded += (_, _) => Motion.Bounce(_button, _dots, _isRunning);
        Unloaded += (_, _) => Motion.Bounce(_button, _dots, false);
        Children.Add(_button);
        Children.Add(_details);
    }

    /// <summary>AI còn đang làm hoặc đang nghĩ tiếp sau các bước này.</summary>
    public bool IsRunning
    {
        get => _isRunning;
        set
        {
            if (_isRunning != value)
            {
                _isRunning = value;
                Motion.Bounce(_button, _dots, value);
            }
        }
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

    private static BoxView Dot()
    {
        var dot = new BoxView { WidthRequest = 4, HeightRequest = 4, CornerRadius = 2, VerticalOptions = LayoutOptions.Center };
        dot.SetToken(BoxView.ColorProperty, ShadToken.MutedForeground);
        return dot;
    }

    private void Update()
    {
        var last = _turns[^1].Text;
        var failed = _turns.Count(turn => turn.Text.StartsWith('✖'));
        ToolTipProperties.SetText(_button, last.StartsWith('✓') || last.StartsWith('✖')
            ? $"Đã làm {_turns.Count} bước" + (failed > 0 ? $", {failed} bước lỗi" : string.Empty)
            : last);
    }
}
