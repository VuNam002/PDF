using System.Collections;
using PdfTricc.UI.Themes;

namespace PdfTricc.UI.Controls;

public class ShadCheckbox : HorizontalStackLayout
{
    public static readonly BindableProperty IsCheckedProperty =
        BindableProperty.Create(nameof(IsChecked), typeof(bool), typeof(ShadCheckbox), false, BindingMode.TwoWay);

    public static readonly BindableProperty TextProperty =
        BindableProperty.Create(nameof(Text), typeof(string), typeof(ShadCheckbox), string.Empty,
            propertyChanged: (b, _, n) => ((ShadCheckbox)b)._label.Text = (string)n);

    private readonly Label _label = Shad.Text(null, 14, true);

    public ShadCheckbox()
    {
        Spacing = 0;
        var box = new CheckBox { VerticalOptions = LayoutOptions.Center, WidthRequest = 36 };
#if WINDOWS
        // Ô gốc của Windows rộng ít nhất 120, đẩy chữ ra xa.
        box.HandlerChanged += (_, _) =>
        {
            if (box.Handler?.PlatformView is Microsoft.UI.Xaml.FrameworkElement native)
            {
                native.MinWidth = 0;
            }
        };
#endif
        box.SetBinding(CheckBox.IsCheckedProperty, new Binding(nameof(IsChecked), BindingMode.TwoWay, source: this));
        _label.VerticalOptions = LayoutOptions.Center;
        Shad.OnTap(_label, () => IsChecked = !IsChecked);
        Children.Add(box);
        Children.Add(_label);
    }

    public bool IsChecked
    {
        get => (bool)GetValue(IsCheckedProperty);
        set => SetValue(IsCheckedProperty, value);
    }

    public string Text
    {
        get => (string)GetValue(TextProperty);
        set => SetValue(TextProperty, value);
    }
}

/// <summary>
/// Công tắc kèm nhãn. Nếu không đặt <see cref="Text"/> thì nhãn tự hiện trạng thái (<see cref="OnText"/>/<see cref="OffText"/>)
/// bằng màu chữ của giao diện, thay cho chữ On/Off gốc của Windows (khó đọc ở chế độ tối).
/// </summary>
public class ShadSwitch : HorizontalStackLayout
{
    public static readonly BindableProperty IsToggledProperty =
        BindableProperty.Create(nameof(IsToggled), typeof(bool), typeof(ShadSwitch), false, BindingMode.TwoWay,
            propertyChanged: (b, _, _) => ((ShadSwitch)b).UpdateLabel());

    public static readonly BindableProperty TextProperty =
        BindableProperty.Create(nameof(Text), typeof(string), typeof(ShadSwitch), string.Empty,
            propertyChanged: (b, _, _) => ((ShadSwitch)b).UpdateLabel());

    public static readonly BindableProperty OnTextProperty =
        BindableProperty.Create(nameof(OnText), typeof(string), typeof(ShadSwitch), "Bật",
            propertyChanged: (b, _, _) => ((ShadSwitch)b).UpdateLabel());

    public static readonly BindableProperty OffTextProperty =
        BindableProperty.Create(nameof(OffText), typeof(string), typeof(ShadSwitch), "Tắt",
            propertyChanged: (b, _, _) => ((ShadSwitch)b).UpdateLabel());

    private readonly Label _label = Shad.Text(null, 13);
    private readonly Border _track;
    private readonly Border _knob = new();

    public ShadSwitch()
    {
        Spacing = 8;
        _track = new Border
        {
            WidthRequest = 40,
            HeightRequest = 22,
            StrokeThickness = ShadTheme.Hairline,
            Padding = 0,
            VerticalOptions = LayoutOptions.Center,
            StrokeShape = new Microsoft.Maui.Controls.Shapes.RoundRectangle { CornerRadius = 11 },
            Content = _knob,
        };
        _knob.WidthRequest = 14;
        _knob.HeightRequest = 14;
        _knob.HorizontalOptions = LayoutOptions.Start;
        _knob.VerticalOptions = LayoutOptions.Center;
        _knob.StrokeThickness = 0;
        _knob.StrokeShape = new Microsoft.Maui.Controls.Shapes.RoundRectangle { CornerRadius = 7 };
        Shad.OnTap(_track, () => IsToggled = !IsToggled);
        Children.Add(_track);
        Children.Add(_label);
        UpdateLabel();
    }

    public bool IsToggled
    {
        get => (bool)GetValue(IsToggledProperty);
        set => SetValue(IsToggledProperty, value);
    }

    public string Text
    {
        get => (string)GetValue(TextProperty);
        set => SetValue(TextProperty, value);
    }

    public string OnText
    {
        get => (string)GetValue(OnTextProperty);
        set => SetValue(OnTextProperty, value);
    }

    public string OffText
    {
        get => (string)GetValue(OffTextProperty);
        set => SetValue(OffTextProperty, value);
    }

    private void UpdateLabel()
    {
        _label.Text = !string.IsNullOrEmpty(Text) ? Text : IsToggled ? OnText : OffText;
        UpdateVisual();
    }

    /// <summary>Tự vẽ công tắc bằng màu của giao diện (sáng/tối) thay cho Switch gốc của Windows, vốn không đổi màu theo chế độ tối của app.</summary>
    private void UpdateVisual()
    {
        if (_track is null)
        {
            return;
        }

        // Bật: nền Primary, núm PrimaryForeground. Tắt: nền Input, viền và núm MutedForeground nên luôn nhìn rõ trên nền sáng lẫn tối.
        _track.SetToken(BackgroundColorProperty, IsToggled ? ShadToken.Primary : ShadToken.Input);
        _track.SetTokenBrush(Border.StrokeProperty, IsToggled ? ShadToken.Primary : ShadToken.MutedForeground);
        _knob.SetToken(BackgroundColorProperty, IsToggled ? ShadToken.PrimaryForeground : ShadToken.MutedForeground);
        _knob.Margin = new Thickness(IsToggled ? 22 : 3, 0, 0, 0);
    }
}

public class RadioGroup : VerticalStackLayout
{
    public static readonly BindableProperty ItemsSourceProperty =
        BindableProperty.Create(nameof(ItemsSource), typeof(IEnumerable), typeof(RadioGroup), null,
            propertyChanged: (b, _, _) => ((RadioGroup)b).Rebuild());

    public static readonly BindableProperty SelectedItemProperty =
        BindableProperty.Create(nameof(SelectedItem), typeof(object), typeof(RadioGroup), null, BindingMode.TwoWay,
            propertyChanged: (b, _, _) => ((RadioGroup)b).Sync());

    private readonly string _group = Guid.NewGuid().ToString("N");
    private readonly List<(object Item, RadioButton Button)> _buttons = [];

    public RadioGroup()
    {
        Spacing = 8;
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

    private void Rebuild()
    {
        Children.Clear();
        _buttons.Clear();
        if (ItemsSource is null)
        {
            return;
        }

        foreach (var item in ItemsSource)
        {
            var captured = item!;
            var button = new RadioButton
            {
                Content = item?.ToString(),
                GroupName = _group,
                FontFamily = ShadTheme.FontRegular,
                FontSize = 14
            };
            button.SetToken(RadioButton.TextColorProperty, ShadToken.Foreground);
            button.CheckedChanged += (_, e) =>
            {
                if (e.Value)
                {
                    SelectedItem = captured;
                }
            };
            _buttons.Add((captured, button));
            Children.Add(button);
        }

        Sync();
    }

    private void Sync()
    {
        foreach (var (item, button) in _buttons)
        {
            var selected = Equals(item, SelectedItem);
            if (button.IsChecked != selected)
            {
                button.IsChecked = selected;
            }
        }
    }
}
