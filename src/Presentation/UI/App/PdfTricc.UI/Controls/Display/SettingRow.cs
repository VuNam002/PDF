using PdfTricc.UI.Themes;

namespace PdfTricc.UI.Controls;

/// <summary>
/// Một dòng cài đặt kiểu shadcn: bên trái tiêu đề và mô tả, bên phải là điều khiển (nút, công tắc, chữ...).
/// Dùng: <c>&lt;controls:SettingRow Title="..." Description="..."&gt;&lt;controls:ShadSwitch /&gt;&lt;/controls:SettingRow&gt;</c>.
/// </summary>
[ContentProperty(nameof(Trailing))]
public class SettingRow : Grid
{
    public static readonly BindableProperty TitleProperty =
        BindableProperty.Create(nameof(Title), typeof(string), typeof(SettingRow), string.Empty,
            propertyChanged: (b, _, v) => ((SettingRow)b)._title.Text = (string?)v);

    public static readonly BindableProperty DescriptionProperty =
        BindableProperty.Create(nameof(Description), typeof(string), typeof(SettingRow), string.Empty,
            propertyChanged: (b, _, v) =>
            {
                var row = (SettingRow)b;
                row._description.Text = (string?)v;
                row._description.IsVisible = !string.IsNullOrWhiteSpace((string?)v);
            });

    public static readonly BindableProperty TrailingProperty =
        BindableProperty.Create(nameof(Trailing), typeof(View), typeof(SettingRow), null,
            propertyChanged: (b, o, n) =>
            {
                var row = (SettingRow)b;
                if (o is View old)
                {
                    row.Children.Remove(old);
                }

                if (n is View view)
                {
                    view.VerticalOptions = LayoutOptions.Center;
                    view.HorizontalOptions = LayoutOptions.End;
                    SetColumn(view, 1);
                    row.Children.Add(view);
                }
            });

    private readonly Label _title = new() { FontFamily = ShadTheme.FontSemibold, FontSize = 14 };
    private readonly Label _description = new() { FontFamily = ShadTheme.FontRegular, FontSize = 13, IsVisible = false };

    public SettingRow()
    {
        Padding = new Thickness(20, 14);
        ColumnSpacing = 24;
        ColumnDefinitions = [new ColumnDefinition(GridLength.Star), new ColumnDefinition(GridLength.Auto)];
        _title.SetToken(Label.TextColorProperty, ShadToken.Foreground);
        _description.SetToken(Label.TextColorProperty, ShadToken.MutedForeground);
        Children.Add(new VerticalStackLayout { Spacing = 2, VerticalOptions = LayoutOptions.Center, Children = { _title, _description } });
    }

    public string Title
    {
        get => (string)GetValue(TitleProperty);
        set => SetValue(TitleProperty, value);
    }

    public string Description
    {
        get => (string)GetValue(DescriptionProperty);
        set => SetValue(DescriptionProperty, value);
    }

    public View? Trailing
    {
        get => (View?)GetValue(TrailingProperty);
        set => SetValue(TrailingProperty, value);
    }
}
