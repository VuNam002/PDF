using PdfTricc.UI.Themes;
using Microsoft.Maui.Controls.Shapes;

namespace PdfTricc.UI.Controls;

public class InputGroup : Border
{
    public static readonly BindableProperty TextProperty =
        BindableProperty.Create(nameof(Text), typeof(string), typeof(InputGroup), string.Empty, BindingMode.TwoWay);

    public static readonly BindableProperty PlaceholderProperty =
        BindableProperty.Create(nameof(Placeholder), typeof(string), typeof(InputGroup), string.Empty);

    public static readonly BindableProperty LeadingProperty =
        BindableProperty.Create(nameof(Leading), typeof(View), typeof(InputGroup), null,
            propertyChanged: (b, _, n) => ((InputGroup)b).SetSlot(0, n as View));

    public static readonly BindableProperty TrailingProperty =
        BindableProperty.Create(nameof(Trailing), typeof(View), typeof(InputGroup), null,
            propertyChanged: (b, _, n) => ((InputGroup)b).SetSlot(2, n as View));

    private readonly Grid _grid;

    public InputGroup()
    {
        Entry = new BareEntry();
        Entry.SetBinding(Microsoft.Maui.Controls.Entry.TextProperty, new Binding(nameof(Text), BindingMode.TwoWay, source: this));
        Entry.SetBinding(Microsoft.Maui.Controls.Entry.PlaceholderProperty, new Binding(nameof(Placeholder), source: this));

        _grid = new Grid
        {
            ColumnDefinitions = { new ColumnDefinition(GridLength.Auto), new ColumnDefinition(GridLength.Star), new ColumnDefinition(GridLength.Auto) },
            ColumnSpacing = 6
        };
        _grid.Add(Entry, 1);

        Content = _grid;
        Padding = new Thickness(10, 0);
        MinimumHeightRequest = 36;
        StrokeThickness = ShadTheme.Hairline;
        StrokeShape = new RoundRectangle { CornerRadius = ShadTheme.FieldRadius };
        this.SetToken(BackgroundColorProperty, ShadToken.Background);
        this.SetTokenBrush(StrokeProperty, ShadToken.Input);
        Entry.Focused += (_, _) => this.SetTokenBrush(StrokeProperty, ShadToken.Ring);
        Entry.Unfocused += (_, _) => this.SetTokenBrush(StrokeProperty, ShadToken.Input);
    }

    public BareEntry Entry { get; }

    public string Text
    {
        get => (string)GetValue(TextProperty);
        set => SetValue(TextProperty, value);
    }

    public string Placeholder
    {
        get => (string)GetValue(PlaceholderProperty);
        set => SetValue(PlaceholderProperty, value);
    }

    public View? Leading
    {
        get => (View?)GetValue(LeadingProperty);
        set => SetValue(LeadingProperty, value);
    }

    public View? Trailing
    {
        get => (View?)GetValue(TrailingProperty);
        set => SetValue(TrailingProperty, value);
    }

    private void SetSlot(int column, View? view)
    {
        foreach (var existing in _grid.Children.OfType<View>().Where(v => _grid.GetColumn(v) == column && v != Entry).ToList())
        {
            _grid.Children.Remove(existing);
        }

        if (view is not null)
        {
            view.VerticalOptions = LayoutOptions.Center;
            _grid.Add(view, column);
        }
    }
}
