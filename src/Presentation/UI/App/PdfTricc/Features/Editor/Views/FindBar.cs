using System.ComponentModel;
using Microsoft.Maui.Controls.Shapes;
using PdfTricc.Features.Editor.Pages;
using PdfTricc.UI.Controls;
using PdfTricc.UI.Themes;

namespace PdfTricc.Features.Editor.Views;

/// <summary>Khung tìm và thay ở góc trên phải vùng xem, cùng các vệt đánh dấu chỗ tìm thấy.</summary>
public sealed class FindBar : Border
{
    private const int MaxMarks = 150;

    private readonly List<BoxView> _marks = [];
    private readonly Input _find = new() { Placeholder = "Tìm trong file", WidthRequest = 210 };
    private PdfPagesView? _viewer;
    private EditorPageViewModel? _viewModel;

    public FindBar()
    {
        StrokeThickness = ShadTheme.Hairline;
        StrokeShape = new RoundRectangle { CornerRadius = 12 };
        Padding = 10;
        Shadow = new Shadow { Brush = new SolidColorBrush(Colors.Black), Opacity = 0.16f, Radius = 16, Offset = new Point(0, 4) };
        this.SetTokenBrush(StrokeProperty, ShadToken.Border);
        this.SetToken(BackgroundColorProperty, ShadToken.Card);
        _find.SetBinding(Entry.TextProperty, nameof(EditorPageViewModel.FindText));
        _find.Completed += (_, _) => _viewModel?.NextMatchCommand.Execute(null);
        var replace = new Input { Placeholder = "Thay bằng", WidthRequest = 210 };
        replace.SetBinding(Entry.TextProperty, nameof(EditorPageViewModel.ReplaceText));
        var status = new Label { FontSize = 12, WidthRequest = 66, HorizontalTextAlignment = TextAlignment.Center, VerticalOptions = LayoutOptions.Center };
        status.SetBinding(Label.TextProperty, nameof(EditorPageViewModel.FindStatus));
        var replaceRow = new HorizontalStackLayout
        {
            Spacing = 4,
            Children = { replace, Button("Thay", string.Empty, nameof(EditorPageViewModel.ReplaceOneCommand), "Thay chỗ đang đánh dấu. Chữ trong ảnh scan thì che đi rồi gõ đè tên mới", nameof(EditorPageViewModel.CanReplace)), Button("Thay tất cả", string.Empty, nameof(EditorPageViewModel.ReplaceAllCommand), "Thay mọi chỗ trong cả file. Trang scan phải đọc xong, và phải là chữ khớp hẳn thì mới bấm được", nameof(EditorPageViewModel.CanReplaceAll)) },
        };
        replaceRow.SetBinding(IsVisibleProperty, nameof(EditorPageViewModel.IsReplacing));
        var replacing = Option("Thay thế", nameof(EditorPageViewModel.IsReplacing), "Thay chữ tìm thấy bằng chữ mới, kể cả chữ trong ảnh scan (Ctrl+H)");
        replacing.SetBinding(IsVisibleProperty, nameof(EditorPageViewModel.CanEdit));
        var scanning = new Label { FontSize = 12, Margin = new Thickness(8, 0) };
        scanning.SetToken(Label.TextColorProperty, ShadToken.MutedForeground);
        scanning.SetBinding(Label.TextProperty, nameof(EditorPageViewModel.ScanStatus));
        scanning.SetBinding(IsVisibleProperty, nameof(EditorPageViewModel.IsReadingScans));
        var near = new Label { FontSize = 12, Margin = new Thickness(8, 0), MaximumWidthRequest = 420, LineBreakMode = LineBreakMode.WordWrap };
        near.SetToken(Label.TextColorProperty, ShadToken.MutedForeground);
        near.SetBinding(Label.TextProperty, nameof(EditorPageViewModel.NearText));
        near.SetBinding(IsVisibleProperty, new Binding($"{nameof(EditorPageViewModel.NearText)}.Length", converter: new NotZero()));
        Content = new VerticalStackLayout
        {
            Spacing = 6,
            Children =
            {
                new HorizontalStackLayout
                {
                    Spacing = 2,
                    Children =
                    {
                        _find, status,
                        Button(string.Empty, LucideIcons.ChevronUp, nameof(EditorPageViewModel.PreviousMatchCommand), "Chỗ trước (Shift+F3)", nameof(EditorPageViewModel.HasMatches)),
                        Button(string.Empty, LucideIcons.ChevronDown, nameof(EditorPageViewModel.NextMatchCommand), "Chỗ sau (Enter, F3)", nameof(EditorPageViewModel.HasMatches)),
                        Button(string.Empty, LucideIcons.X, nameof(EditorPageViewModel.CloseFindCommand), "Đóng (Esc)", null),
                    },
                },
                replaceRow,
                new HorizontalStackLayout
                {
                    Spacing = 4,
                    Children =
                    {
                        Option("Bỏ qua dấu", nameof(EditorPageViewModel.IgnoreAccents), "Gõ “hop dong” cũng tìm ra “Hợp đồng”"),
                        Option("Hoa/thường", nameof(EditorPageViewModel.MatchCase), "Phân biệt chữ hoa và chữ thường"),
                        Option("Cả từ", nameof(EditorPageViewModel.WholeWord), "Chỉ tìm từ nguyên vẹn"),
                        replacing,
                    },
                },
                scanning,
                near,
            },
        };
    }

    private static RibbonButton Button(string text, string icon, string command, string hint, string? enabled)
    {
        var button = new RibbonButton { Text = text, Icon = icon };
        button.SetBinding(Microsoft.Maui.Controls.Button.CommandProperty, command);
        if (enabled is not null)
        {
            button.SetBinding(IsEnabledProperty, enabled);
        }

        ToolTipProperties.SetText(button, hint);
        return button;
    }

    private static Toggle Option(string text, string path, string hint)
    {
        var toggle = new Toggle { Text = text, FontSize = 12, HeightRequest = 28, MinimumHeightRequest = 28, Padding = new Thickness(8, 0) };
        toggle.SetBinding(Toggle.IsOnProperty, path, BindingMode.TwoWay);
        ToolTipProperties.SetText(toggle, hint);
        return toggle;
    }

    private sealed class NotZero : IValueConverter
    {
        public object Convert(object? value, Type targetType, object? parameter, System.Globalization.CultureInfo culture) => value is > 0;

        public object ConvertBack(object? value, Type targetType, object? parameter, System.Globalization.CultureInfo culture) => throw new NotSupportedException();
    }

    internal void Attach(PdfPagesView viewer, EditorPageViewModel viewModel)
    {
        (_viewer, _viewModel) = (viewer, viewModel);
        viewer.Arranged += (_, _) => Mark();
        viewModel.PropertyChanged += OnViewModelChanged;
    }

    private void OnViewModelChanged(object? sender, PropertyChangedEventArgs e)
    {
        switch (e.PropertyName)
        {
            case nameof(EditorPageViewModel.IsFinding) when _viewModel!.IsFinding:
                FocusInput();
                break;
            case nameof(EditorPageViewModel.MatchIndex):
                Mark();
                if (_viewModel!.MatchIndex is >= 0 and var index && _marks.Count > 0 && _viewModel.Matches[index].Page == _viewModel.CurrentPage)
                {
                    _viewer!.KeepVisible(_marks[0], 130); // không nằm khuất sau khung tìm
                    _viewer.KeepVisibleAcross(_marks[0]);
                }

                break;
            case nameof(EditorPageViewModel.Matches) or nameof(EditorPageViewModel.CurrentPage):
                Mark();
                break;
        }
    }

    public void FocusInput() => Dispatcher.Dispatch(() =>
    {
        _find.Focus();
        _find.CursorPosition = 0;
        _find.SelectionLength = _find.Text?.Length ?? 0;
    });

    // Chỗ đang đứng màu cam, luôn là vệt đầu tiên; các chỗ khác ở trang đang xem và trang liền kề màu vàng, chỗ chỉ gần giống màu xanh.
    private void Mark()
    {
        if (_viewer is null || _viewModel is null)
        {
            return;
        }

        var (matches, current, page) = (_viewModel.Matches, _viewModel.MatchIndex, _viewModel.CurrentPage);
        var shown = matches.Where((m, i) => i != current && Math.Abs(m.Page - page) <= 1).SelectMany(m => m.Parts.Select(p => (m.Page, Area: p, m.IsNear))).Take(MaxMarks).ToList();
        var active = 0;
        if (current >= 0 && current < matches.Count)
        {
            shown.InsertRange(0, matches[current].Parts.Select(p => (matches[current].Page, p, matches[current].IsNear)));
            active = matches[current].Parts.Count;
        }

        while (_marks.Count > shown.Count)
        {
            _viewer.RemoveOverlay(_marks[^1]);
            _marks.RemoveAt(_marks.Count - 1);
        }

        while (_marks.Count < shown.Count)
        {
            _marks.Add(new BoxView { InputTransparent = true, ZIndex = 9 });
        }

        for (var i = 0; i < shown.Count; i++)
        {
            _marks[i].Color = i < active ? Color.FromRgba(255, 120, 0, 110) : shown[i].IsNear ? Color.FromRgba(60, 150, 255, 80) : Color.FromRgba(255, 215, 0, 90);
            var (area, scale) = (shown[i].Area, _viewer.PixelsPerPoint);
            _viewer.PlaceOverlay(_marks[i], shown[i].Page, new Rect(area.X * scale - 1, area.Y * scale, area.Width * scale + 2, area.Height * scale));
        }
    }
}
