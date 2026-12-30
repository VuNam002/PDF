using PdfTricc.UI.Themes;
using Microsoft.Maui.Controls.Shapes;

namespace PdfTricc.UI.Controls;

public class InputOtp : HorizontalStackLayout
{
    public static readonly BindableProperty LengthProperty =
        BindableProperty.Create(nameof(Length), typeof(int), typeof(InputOtp), 6,
            propertyChanged: (b, _, _) => ((InputOtp)b).Rebuild());

    public static readonly BindableProperty ValueProperty =
        BindableProperty.Create(nameof(Value), typeof(string), typeof(InputOtp), string.Empty, BindingMode.TwoWay);

    private readonly List<BareEntry> _entries = [];

    public InputOtp()
    {
        Spacing = 8;
        Rebuild();
    }

    public event EventHandler<string>? Completed;

    public int Length
    {
        get => (int)GetValue(LengthProperty);
        set => SetValue(LengthProperty, value);
    }

    public string Value
    {
        get => (string)GetValue(ValueProperty);
        set => SetValue(ValueProperty, value);
    }

    private void Rebuild()
    {
        Children.Clear();
        _entries.Clear();
        for (var i = 0; i < Length; i++)
        {
            var index = i;
            var entry = new BareEntry
            {
                MaxLength = 1,
                HorizontalTextAlignment = TextAlignment.Center,
                VerticalTextAlignment = TextAlignment.Center,
                FontSize = 16,
                Keyboard = Keyboard.Numeric
            };
            var box = new Border
            {
                Content = entry,
                WidthRequest = 40,
                HeightRequest = 40,
                StrokeThickness = ShadTheme.Hairline,
                StrokeShape = new RoundRectangle { CornerRadius = 6 }
            };
            box.SetToken(BackgroundColorProperty, ShadToken.Background);
            box.SetTokenBrush(Border.StrokeProperty, ShadToken.Input);
            entry.Focused += (_, _) => box.SetTokenBrush(Border.StrokeProperty, ShadToken.Ring);
            entry.Unfocused += (_, _) => box.SetTokenBrush(Border.StrokeProperty, ShadToken.Input);
            entry.TextChanged += (_, e) => OnTextChanged(index, e.NewTextValue);
            _entries.Add(entry);
            Children.Add(box);
        }
    }

    private void OnTextChanged(int index, string? text)
    {
        Value = string.Concat(_entries.Select(e => e.Text ?? string.Empty));
        if (!string.IsNullOrEmpty(text) && index + 1 < _entries.Count)
        {
            _entries[index + 1].Focus();
        }
        else if (string.IsNullOrEmpty(text) && index > 0)
        {
            _entries[index - 1].Focus();
        }

        if (Value.Length == Length)
        {
            Completed?.Invoke(this, Value);
        }
    }
}
