using PdfTricc.UI.Themes;

namespace PdfTricc.UI.Controls;

public class ShadIcon : Label
{
    public static readonly BindableProperty GlyphProperty =
        BindableProperty.Create(nameof(Glyph), typeof(string), typeof(ShadIcon), string.Empty,
            propertyChanged: (b, _, n) => ((ShadIcon)b).Text = (string)n);

    public static readonly BindableProperty NameProperty =
        BindableProperty.Create(nameof(IconName), typeof(string), typeof(ShadIcon), string.Empty,
            propertyChanged: (b, _, n) => ((ShadIcon)b).Glyph = LucideIcons.Resolve((string)n));

    public static readonly BindableProperty SizeProperty =
        BindableProperty.Create(nameof(Size), typeof(double), typeof(ShadIcon), 16d,
            propertyChanged: (b, _, n) => ((ShadIcon)b).FontSize = (double)n);

    public static readonly BindableProperty TokenProperty =
        BindableProperty.Create(nameof(Token), typeof(ShadToken), typeof(ShadIcon), ShadToken.Foreground,
            propertyChanged: (b, _, n) => ((ShadIcon)b).SetToken(TextColorProperty, (ShadToken)n));

    public ShadIcon()
    {
        FontFamily = LucideIcons.FontFamily;
        FontSize = 16;
        HorizontalTextAlignment = TextAlignment.Center;
        VerticalTextAlignment = TextAlignment.Center;
        HorizontalOptions = LayoutOptions.Start;
        VerticalOptions = LayoutOptions.Center;
        this.SetToken(TextColorProperty, ShadToken.Foreground);
    }

    public string Glyph
    {
        get => (string)GetValue(GlyphProperty);
        set => SetValue(GlyphProperty, value);
    }

    public string IconName
    {
        get => (string)GetValue(NameProperty);
        set => SetValue(NameProperty, value);
    }

    public double Size
    {
        get => (double)GetValue(SizeProperty);
        set => SetValue(SizeProperty, value);
    }

    public ShadToken Token
    {
        get => (ShadToken)GetValue(TokenProperty);
        set => SetValue(TokenProperty, value);
    }
}
