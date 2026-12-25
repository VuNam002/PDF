using PdfTricc.UI.Themes;

namespace PdfTricc.UI.Controls;

[ContentProperty(nameof(Field))]
public class FormField : VerticalStackLayout
{
    public static readonly BindableProperty LabelProperty =
        BindableProperty.Create(nameof(Label), typeof(string), typeof(FormField), string.Empty,
            propertyChanged: (b, _, n) => ((FormField)b).Update());

    public static readonly BindableProperty DescriptionProperty =
        BindableProperty.Create(nameof(Description), typeof(string), typeof(FormField), string.Empty,
            propertyChanged: (b, _, n) => ((FormField)b).Update());

    public static readonly BindableProperty ErrorProperty =
        BindableProperty.Create(nameof(Error), typeof(string), typeof(FormField), string.Empty,
            propertyChanged: (b, _, n) => ((FormField)b).Update());

    public static readonly BindableProperty FieldProperty =
        BindableProperty.Create(nameof(Field), typeof(View), typeof(FormField), null,
            propertyChanged: (b, _, n) => ((FormField)b).Update());

    private readonly Microsoft.Maui.Controls.Label _label = Shad.Text(null, 14, true);
    private readonly Microsoft.Maui.Controls.Label _description = Shad.Text(null, 13, false, ShadToken.MutedForeground);
    private readonly Microsoft.Maui.Controls.Label _error = Shad.Text(null, 13, true, ShadToken.Destructive);

    public FormField()
    {
        Spacing = 8;
        Update();
    }

    public string Label
    {
        get => (string)GetValue(LabelProperty);
        set => SetValue(LabelProperty, value);
    }

    public string Description
    {
        get => (string)GetValue(DescriptionProperty);
        set => SetValue(DescriptionProperty, value);
    }

    public string Error
    {
        get => (string)GetValue(ErrorProperty);
        set => SetValue(ErrorProperty, value);
    }

    public View? Field
    {
        get => (View?)GetValue(FieldProperty);
        set => SetValue(FieldProperty, value);
    }

    private void Update()
    {
        Children.Clear();
        _label.Text = Label;
        _description.Text = Description;
        _error.Text = Error;
        var hasError = !string.IsNullOrWhiteSpace(Error);
        if (hasError)
        {
            _label.SetToken(Microsoft.Maui.Controls.Label.TextColorProperty, ShadToken.Destructive);
        }
        else
        {
            _label.SetToken(Microsoft.Maui.Controls.Label.TextColorProperty, ShadToken.Foreground);
        }

        if (!string.IsNullOrWhiteSpace(Label))
        {
            Children.Add(_label);
        }

        if (Field is not null)
        {
            Children.Add(Field);
        }

        if (!string.IsNullOrWhiteSpace(Description))
        {
            Children.Add(_description);
        }

        if (hasError)
        {
            Children.Add(_error);
        }
    }
}
