using System.Collections;
using PdfTricc.UI.Themes;
using Microsoft.Maui.Controls.Shapes;

namespace PdfTricc.UI.Controls;

/// <summary>
/// Nút chọn một trong vài lựa chọn kiểu shadcn "Tabs": nền xám nhạt bo tròn, lựa chọn đang chọn nổi lên như một thẻ trắng.
/// </summary>
public sealed class SegmentedControl : Border
{
    public static readonly BindableProperty ItemsSourceProperty =
        BindableProperty.Create(nameof(ItemsSource), typeof(IEnumerable), typeof(SegmentedControl), null,
            propertyChanged: (b, _, _) => ((SegmentedControl)b).Render());

    public static readonly BindableProperty SelectedItemProperty =
        BindableProperty.Create(nameof(SelectedItem), typeof(object), typeof(SegmentedControl), null, BindingMode.TwoWay,
            propertyChanged: (b, _, _) => ((SegmentedControl)b).Render());

    private readonly HorizontalStackLayout _row = new() { Spacing = 2 };

    public SegmentedControl()
    {
        Content = _row;
        Padding = new Thickness(3);
        StrokeThickness = 0;
        StrokeShape = new RoundRectangle { CornerRadius = 8 };
        HorizontalOptions = LayoutOptions.Start;
        VerticalOptions = LayoutOptions.Center;
        this.SetToken(BackgroundColorProperty, ShadToken.Muted);
    }

    public IEnumerable? ItemsSource
    {
        get => (IEnumerable?)GetValue(ItemsSourceProperty);
        set => SetValue(ItemsSourceProperty, value);
    }

    public object? SelectedItem
    {
        get => GetValue(SelectedItemProperty);
        set => SetValue(SelectedItemProperty, value);
    }

    private void Render()
    {
        _row.Children.Clear();
        if (ItemsSource is null)
        {
            return;
        }

        foreach (var item in ItemsSource)
        {
            var captured = item;
            var active = Equals(item, SelectedItem);
            var tab = new Border
            {
                Content = Shad.Text(item?.ToString(), 13, true, active ? ShadToken.Foreground : ShadToken.MutedForeground),
                Padding = new Thickness(14, 5),
                StrokeThickness = 0,
                StrokeShape = new RoundRectangle { CornerRadius = 6 },
            };
            if (active)
            {
                tab.SetToken(BackgroundColorProperty, ShadToken.Background);
                tab.Shadow = new Shadow { Brush = new SolidColorBrush(Colors.Black), Opacity = 0.08f, Radius = 2, Offset = new Point(0, 1) };
            }

            Shad.OnTap(tab, () => SelectedItem = captured);
            _row.Children.Add(tab);
        }
    }
}
