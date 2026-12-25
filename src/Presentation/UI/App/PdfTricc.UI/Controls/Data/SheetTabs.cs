using PdfTricc.UI.Themes;

namespace PdfTricc.UI.Controls;

/// <summary>
/// Thanh tab dính liền đáy bảng như tab trang tính Excel: tab đang chọn cùng màu ô, có vạch đen trên đầu.
/// </summary>
public sealed class SheetTabs : HorizontalStackLayout
{
    public static readonly BindableProperty TitlesProperty =
        BindableProperty.Create(nameof(Titles), typeof(string[]), typeof(SheetTabs), Array.Empty<string>(),
            propertyChanged: (b, _, _) => ((SheetTabs)b).Rebuild());

    public static readonly BindableProperty SelectedIndexProperty =
        BindableProperty.Create(nameof(SelectedIndex), typeof(int), typeof(SheetTabs), 0, BindingMode.TwoWay,
            propertyChanged: (b, _, _) => ((SheetTabs)b).Rebuild());

    public SheetTabs()
    {
        Spacing = 0;
    }

    /// <summary>Tên các tab.</summary>
    public string[] Titles
    {
        get => (string[])GetValue(TitlesProperty);
        set => SetValue(TitlesProperty, value);
    }

    /// <summary>Chỉ số tab đang chọn.</summary>
    public int SelectedIndex
    {
        get => (int)GetValue(SelectedIndexProperty);
        set => SetValue(SelectedIndexProperty, value);
    }

    private void Rebuild()
    {
        Children.Clear();
        for (var i = 0; i < Titles.Length; i++)
        {
            var index = i;
            var selected = i == SelectedIndex;
            var label = new Label
            {
                Text = Titles[i],
                FontSize = 12,
                FontFamily = selected ? "OpenSansSemibold" : "OpenSansRegular",
                Padding = new Thickness(16, 6),
                VerticalTextAlignment = TextAlignment.Center,
            };
            label.SetToken(Label.TextColorProperty, selected ? ShadToken.TabTextActive : ShadToken.TabText);

            var bar = new BoxView { HeightRequest = 2, Color = Colors.Transparent };
            var tab = new VerticalStackLayout { Spacing = 0, Children = { bar, label } };
            if (selected)
            {
                bar.SetToken(BoxView.ColorProperty, ShadToken.TabTextActive);
                tab.SetToken(BackgroundColorProperty, ShadToken.GridCell);
            }

            var tap = new TapGestureRecognizer();
            tap.Tapped += (_, _) => SelectedIndex = index;
            tab.GestureRecognizers.Add(tap);
            Children.Add(tab);
        }
    }
}
