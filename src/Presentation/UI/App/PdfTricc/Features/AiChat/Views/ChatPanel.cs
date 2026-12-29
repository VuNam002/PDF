using System.Collections.Specialized;
using Microsoft.Maui.Controls.Shapes;
using PdfTricc.Application.Common.Ai;
using PdfTricc.Features.AiChat.Pages;
using PdfTricc.Features.AiChat.Services;
using PdfTricc.UI.Controls;
using PdfTricc.UI.Themes;

namespace PdfTricc.Features.AiChat.Views;

/// <summary>Khung chat AI bên phải, kiểu VS Code: hỏi đáp về file PDF đang mở.</summary>
internal sealed class ChatPanel : ContentView
{
    private readonly ChatViewModel _viewModel;
    private readonly VerticalStackLayout _list = new() { Spacing = 10, Padding = new Thickness(10, 10, 10, 14) };
    private readonly ScrollView _scroll;
    private readonly Label _provider = new() { FontSize = 12, VerticalOptions = LayoutOptions.Center };

    public ChatPanel(ChatViewModel viewModel)
    {
        _viewModel = viewModel;
        BindingContext = viewModel;
        WidthRequest = 340;

        _scroll = new ScrollView { Content = _list, VerticalOptions = LayoutOptions.Fill };

        var grid = new Grid { RowDefinitions = [new(GridLength.Auto), new(GridLength.Star), new(GridLength.Auto)] };
        grid.Add(Header(), 0, 0);
        grid.Add(Body(), 0, 1);
        grid.Add(Composer(), 0, 2);
        Content = grid;

        viewModel.Messages.CollectionChanged += OnMessagesChanged;
        viewModel.Scrolled += (_, _) => Dispatcher.Dispatch(ScrollToEnd);
        AiSettings.Changed += () => Dispatcher.Dispatch(UpdateProvider);
    }

    /// <summary>Người dùng bấm đóng khung.</summary>
    public event EventHandler? CloseRequested;

    /// <summary>Người dùng bấm thu gọn khung chat về nút tròn.</summary>
    public event EventHandler? CollapseRequested;

    private View Header()
    {
        var title = new Label { Text = "Trợ lý AI", FontSize = 14, FontFamily = ShadTheme.FontSemibold, VerticalOptions = LayoutOptions.Center };
        var collapse = IconButton(LucideIcons.Minimize2, "Thu gọn về nút tròn", () => CollapseRequested?.Invoke(this, EventArgs.Empty));
        var clear = IconButton(LucideIcons.Trash2, "Xoá hội thoại", () => _viewModel.ClearCommand.Execute(null));
        var close = IconButton(LucideIcons.X, "Đóng khung này", () => CloseRequested?.Invoke(this, EventArgs.Empty));
        var top = new Grid { ColumnDefinitions = [new(GridLength.Star), new(GridLength.Auto), new(GridLength.Auto), new(GridLength.Auto)], Padding = new Thickness(14, 8, 6, 4), HeightRequest = 44 };
        top.Add(title, 0);
        top.Add(collapse, 1);
        top.Add(clear, 2);
        top.Add(close, 3);
        var box = new Grid { RowDefinitions = [new(GridLength.Auto), new(GridLength.Auto)] };
        box.Add(top, 0, 0);
        box.Add(Line(), 0, 1);
        return box;
    }

    private View Body()
    {
        var host = new Grid();

        var hint = new Label
        {
            Text = "Hỏi bất cứ điều gì về file PDF đang mở: tóm tắt, tìm thông tin, giải thích. Có thể nhờ nhận dạng chữ, chuyển trang scan hay xuất Word (sẽ hỏi trước khi đổi file).",
            FontSize = 13, HorizontalTextAlignment = TextAlignment.Center, Margin = new Thickness(24),
            HorizontalOptions = LayoutOptions.Center, VerticalOptions = LayoutOptions.Center,
        };
        hint.SetToken(Label.TextColorProperty, ShadToken.MutedForeground);
        hint.SetBinding(IsVisibleProperty, new Binding(nameof(ChatViewModel.HasMessages), converter: Not));

        var setupButton = new ShadButton { Text = "Mở Cài đặt", Size = ButtonSize.Sm };
        setupButton.Clicked += (_, _) => _viewModel.OpenSettingsCommand.Execute(null);
        var setup = new VerticalStackLayout
        {
            Spacing = 10, Padding = new Thickness(20), HorizontalOptions = LayoutOptions.Center, VerticalOptions = LayoutOptions.Center,
            Children =
            {
                new Label { Text = "Chưa cấu hình AI", FontFamily = ShadTheme.FontSemibold, FontSize = 15, HorizontalTextAlignment = TextAlignment.Center },
                Muted("Chọn nhà cung cấp và nhập khóa API trong Cài đặt để bắt đầu trò chuyện."),
                setupButton,
            },
        };
        setup.SetBinding(IsVisibleProperty, new Binding(nameof(ChatViewModel.NeedsSetup)));

        host.Add(_scroll);
        host.Add(hint);
        host.Add(setup);
        return host;
    }

    private View Composer()
    {
        var input = new BareTextarea { Placeholder = "Hỏi về file PDF…", MinimumHeightRequest = 24, MaximumHeightRequest = 140, FontSize = 14, Margin = 0 };
        input.SetToken(BackgroundColorProperty, ShadToken.Card);
        input.SetBinding(Microsoft.Maui.Controls.InputView.TextProperty, new Binding(nameof(ChatViewModel.Input), BindingMode.TwoWay));

        _provider.SetToken(Label.TextColorProperty, ShadToken.MutedForeground);
        var tap = new TapGestureRecognizer();
        tap.Tapped += (_, _) => _viewModel.OpenSettingsCommand.Execute(null);
        _provider.GestureRecognizers.Add(tap);
        ToolTipProperties.SetText(_provider, "Đổi AI trong Cài đặt");
        UpdateProvider();

        var send = new ShadButton { Text = LucideIcons.ArrowUp, FontFamily = ShadTheme.FontIcon, FontSize = 16, WidthRequest = 34, HeightRequest = 34, Padding = 0 };
        send.SetBinding(IsVisibleProperty, new Binding(nameof(ChatViewModel.IsBusy), converter: Not));
        send.Clicked += (_, _) => _viewModel.SendCommand.Execute(null);
        ToolTipProperties.SetText(send, "Gửi");

        var stop = new ShadButton { Text = LucideIcons.Square, FontFamily = ShadTheme.FontIcon, FontSize = 13, WidthRequest = 34, HeightRequest = 34, Padding = 0, Variant = ButtonVariant.Destructive };
        stop.SetBinding(IsVisibleProperty, new Binding(nameof(ChatViewModel.IsBusy)));
        stop.Clicked += (_, _) => _viewModel.StopCommand.Execute(null);
        ToolTipProperties.SetText(stop, "Dừng");

        var action = new Grid { HorizontalOptions = LayoutOptions.End };
        action.Add(send);
        action.Add(stop);

        var bottom = new Grid { ColumnDefinitions = [new(GridLength.Star), new(GridLength.Auto)], VerticalOptions = LayoutOptions.End };
        bottom.Add(_provider, 0);
        bottom.Add(action, 1);

        var inner = new Grid { RowDefinitions = [new(GridLength.Auto), new(GridLength.Auto)], RowSpacing = 6 };
        inner.Add(input, 0, 0);
        inner.Add(bottom, 0, 1);

        var box = new Border
        {
            Content = inner,
            Padding = new Thickness(12, 10),
            StrokeThickness = 1,
            StrokeShape = new RoundRectangle { CornerRadius = 14 },
        };
        box.SetToken(BackgroundColorProperty, ShadToken.Card);
        box.SetTokenBrush(Border.StrokeProperty, ShadToken.Input);

        return new Grid { Padding = new Thickness(10, 8, 10, 12), Children = { box } };
    }

    private void UpdateProvider() => _provider.Text = AiSettings.Provider switch
    {
        AiProvider.Claude => "Claude",
        AiProvider.OpenAi => "ChatGPT",
        AiProvider.Gemini => "Gemini",
        AiProvider.DeepSeek => "DeepSeek",
        _ => "Ollama",
    };

    private void OnMessagesChanged(object? sender, NotifyCollectionChangedEventArgs e)
    {
        if (e.Action == NotifyCollectionChangedAction.Reset)
        {
            _list.Children.Clear();
            return;
        }

        if (e.Action == NotifyCollectionChangedAction.Remove && e.OldStartingIndex >= 0 && e.OldStartingIndex < _list.Children.Count)
        {
            _list.Children.RemoveAt(e.OldStartingIndex); // gỡ cả bong bóng tương ứng (vd bong bóng rỗng khi lỗi)
            return;
        }

        if (e.NewItems is not null)
        {
            foreach (ChatTurn turn in e.NewItems)
            {
                _list.Children.Add(Bubble(turn));
            }

            Dispatcher.Dispatch(ScrollToEnd);
        }
    }

    private static View Bubble(ChatTurn turn)
    {
        if (turn.IsTool)
        {
            var note = new Label { FontSize = 12, LineBreakMode = LineBreakMode.WordWrap, HorizontalTextAlignment = TextAlignment.Center, Margin = new Thickness(10, 1) };
            note.SetBinding(Label.TextProperty, new Binding(nameof(ChatTurn.Text), source: turn));
            note.SetToken(Label.TextColorProperty, ShadToken.MutedForeground);
            return note;
        }

        var label = new Label { FontSize = 14, LineBreakMode = LineBreakMode.WordWrap };
        label.SetBinding(Label.TextProperty, new Binding(nameof(ChatTurn.Text), source: turn));
        label.SetToken(Label.TextColorProperty, turn.IsUser ? ShadToken.PrimaryForeground : ShadToken.Foreground);

        var border = new Border
        {
            Content = label,
            Padding = new Thickness(12, 9),
            StrokeThickness = 0,
            StrokeShape = new RoundRectangle { CornerRadius = 14 },
            MaximumWidthRequest = 280,
            HorizontalOptions = turn.IsUser ? LayoutOptions.End : LayoutOptions.Start,
        };
        border.SetToken(BackgroundColorProperty, turn.IsUser ? ShadToken.Primary : ShadToken.Muted);
        return border;
    }

    private void ScrollToEnd()
    {
        if (_list.Children.Count > 0)
        {
            _scroll.ScrollToAsync(_list, ScrollToPosition.End, true).FireAndForget();
        }
    }

    private static Label Muted(string text)
    {
        var label = new Label { Text = text, FontSize = 13, HorizontalTextAlignment = TextAlignment.Center };
        label.SetToken(Label.TextColorProperty, ShadToken.MutedForeground);
        return label;
    }

    private static BoxView Line()
    {
        var line = new BoxView { HeightRequest = 1 };
        line.SetToken(BoxView.ColorProperty, ShadToken.Border);
        return line;
    }

    private static RibbonButton IconButton(string icon, string tip, Action run)
    {
        var button = new RibbonButton { Icon = icon, WidthRequest = 28, HeightRequest = 28, Padding = 0 };
        ToolTipProperties.SetText(button, tip);
        button.Clicked += (_, _) => run();
        return button;
    }

    private static readonly IValueConverter Not = new InvertBool();

    private sealed class InvertBool : IValueConverter
    {
        public object Convert(object? value, Type targetType, object? parameter, System.Globalization.CultureInfo culture) => value is not true;

        public object ConvertBack(object? value, Type targetType, object? parameter, System.Globalization.CultureInfo culture) => value is not true;
    }
}
