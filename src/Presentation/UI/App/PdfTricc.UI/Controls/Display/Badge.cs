using PdfTricc.UI.Themes;
using Microsoft.Maui.Controls.Shapes;

namespace PdfTricc.UI.Controls;

public class Badge : Border
{
    public static readonly BindableProperty TextProperty =
        BindableProperty.Create(nameof(Text), typeof(string), typeof(Badge), string.Empty,
            propertyChanged: (b, _, n) => ((Badge)b)._label.Text = (string)n);

    public static readonly BindableProperty VariantProperty =
        BindableProperty.Create(nameof(Variant), typeof(BadgeVariant), typeof(Badge), BadgeVariant.Default,
            propertyChanged: (b, _, _) => ((Badge)b).ApplyVariant());

    private readonly Label _label;

    public Badge()
    {
        _label = new Label
        {
            FontFamily = "OpenSansSemibold",
            FontSize = 12,
            HorizontalTextAlignment = TextAlignment.Center,
            VerticalTextAlignment = TextAlignment.Center
        };

        Content = _label;
        Padding = new Thickness(10, 2);
        StrokeThickness = ShadTheme.Hairline;
        StrokeShape = new RoundRectangle { CornerRadius = 999 };
        HorizontalOptions = LayoutOptions.Start;
        VerticalOptions = LayoutOptions.Center;
        ApplyVariant();
    }

    public string Text
    {
        get => (string)GetValue(TextProperty);
        set => SetValue(TextProperty, value);
    }

    public BadgeVariant Variant
    {
        get => (BadgeVariant)GetValue(VariantProperty);
        set => SetValue(VariantProperty, value);
    }

    private void ApplyVariant()
    {
        switch (Variant)
        {
            case BadgeVariant.Secondary:
                Apply(ShadcnColors.Secondary, ShadcnColors.DarkSecondary, ShadcnColors.SecondaryForeground, ShadcnColors.DarkSecondaryForeground, Colors.Transparent, Colors.Transparent);
                break;
            case BadgeVariant.Outline:
                Apply(Colors.Transparent, Colors.Transparent, ShadcnColors.Foreground, ShadcnColors.DarkForeground, ShadcnColors.Border, ShadcnColors.DarkBorder);
                break;
            case BadgeVariant.Destructive:
                Apply(ShadcnColors.Destructive, ShadcnColors.DarkDestructive, ShadcnColors.DestructiveForeground, ShadcnColors.DarkDestructiveForeground, Colors.Transparent, Colors.Transparent);
                break;
            default:
                Apply(ShadcnColors.Primary, ShadcnColors.DarkPrimary, ShadcnColors.PrimaryForeground, ShadcnColors.DarkPrimaryForeground, Colors.Transparent, Colors.Transparent);
                break;
        }
    }

    private void Apply(Color background, Color darkBackground, Color foreground, Color darkForeground, Color border, Color darkBorder)
    {
        this.SetThemeColor(BackgroundColorProperty, background, darkBackground);
        this.SetThemeBrush(StrokeProperty, border, darkBorder);
        _label.SetThemeColor(Label.TextColorProperty, foreground, darkForeground);
    }
}
