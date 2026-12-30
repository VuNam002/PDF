using PdfTricc.UI.Themes;
using Microsoft.Maui.Controls.Shapes;

namespace PdfTricc.UI.Controls;

public class Alert : Border
{
    public static readonly BindableProperty TitleProperty =
        BindableProperty.Create(nameof(Title), typeof(string), typeof(Alert), string.Empty,
            propertyChanged: (b, _, n) => ((Alert)b)._title.Text = (string)n);

    public static readonly BindableProperty DescriptionProperty =
        BindableProperty.Create(nameof(Description), typeof(string), typeof(Alert), string.Empty,
            propertyChanged: (b, _, n) => ((Alert)b)._description.Text = (string)n);

    public static readonly BindableProperty VariantProperty =
        BindableProperty.Create(nameof(Variant), typeof(AlertVariant), typeof(Alert), AlertVariant.Default,
            propertyChanged: (b, _, _) => ((Alert)b).ApplyVariant());

    private readonly Label _title;
    private readonly Label _description;

    public Alert()
    {
        _title = new Label { FontFamily = "OpenSansSemibold", FontSize = 14 };
        _description = new Label { FontFamily = "OpenSansRegular", FontSize = 14 };

        Content = new VerticalStackLayout { Spacing = 4, Children = { _title, _description } };
        Padding = new Thickness(16, 12);
        StrokeThickness = ShadTheme.Hairline;
        StrokeShape = new RoundRectangle { CornerRadius = 8 };
        this.SetThemeColor(BackgroundColorProperty, ShadcnColors.Background, ShadcnColors.DarkBackground);
        ApplyVariant();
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

    public AlertVariant Variant
    {
        get => (AlertVariant)GetValue(VariantProperty);
        set => SetValue(VariantProperty, value);
    }

    private void ApplyVariant()
    {
        if (Variant == AlertVariant.Destructive)
        {
            this.SetThemeBrush(StrokeProperty, ShadcnColors.Destructive, ShadcnColors.DarkDestructive);
            _title.SetThemeColor(Label.TextColorProperty, ShadcnColors.Destructive, ShadcnColors.Destructive);
            _description.SetThemeColor(Label.TextColorProperty, ShadcnColors.Destructive, ShadcnColors.Destructive);
            return;
        }

        this.SetThemeBrush(StrokeProperty, ShadcnColors.Border, ShadcnColors.DarkBorder);
        _title.SetThemeColor(Label.TextColorProperty, ShadcnColors.Foreground, ShadcnColors.DarkForeground);
        _description.SetThemeColor(Label.TextColorProperty, ShadcnColors.MutedForeground, ShadcnColors.DarkMutedForeground);
    }
}
