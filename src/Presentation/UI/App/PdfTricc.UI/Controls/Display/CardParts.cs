using PdfTricc.UI.Themes;

namespace PdfTricc.UI.Controls;

public class CardHeader : VerticalStackLayout
{
    public CardHeader()
    {
        Spacing = 6;
    }
}

public class CardTitle : Label
{
    public CardTitle()
    {
        FontFamily = ShadTheme.FontSemibold;
        FontSize = 18;
        this.SetToken(TextColorProperty, ShadToken.Foreground);
    }
}

public class CardDescription : Label
{
    public CardDescription()
    {
        FontFamily = ShadTheme.FontRegular;
        FontSize = 14;
        this.SetToken(TextColorProperty, ShadToken.MutedForeground);
    }
}

public class CardContent : ContentView
{
}

public class CardFooter : HorizontalStackLayout
{
    public CardFooter()
    {
        Spacing = 8;
    }
}

public class Typography : Label
{
    public static readonly BindableProperty KindProperty =
        BindableProperty.Create(nameof(Kind), typeof(TypographyKind), typeof(Typography), TypographyKind.P,
            propertyChanged: (b, _, _) => ((Typography)b).Apply());

    public Typography()
    {
        Apply();
    }

    public TypographyKind Kind
    {
        get => (TypographyKind)GetValue(KindProperty);
        set => SetValue(KindProperty, value);
    }

    private void Apply()
    {
        var (size, semibold, token) = Kind switch
        {
            TypographyKind.H1 => (36d, true, ShadToken.Foreground),
            TypographyKind.H2 => (30d, true, ShadToken.Foreground),
            TypographyKind.H3 => (24d, true, ShadToken.Foreground),
            TypographyKind.H4 => (20d, true, ShadToken.Foreground),
            TypographyKind.Lead => (20d, false, ShadToken.MutedForeground),
            TypographyKind.Large => (18d, true, ShadToken.Foreground),
            TypographyKind.Small => (13d, true, ShadToken.Foreground),
            TypographyKind.Muted => (14d, false, ShadToken.MutedForeground),
            _ => (14d, false, ShadToken.Foreground)
        };
        FontSize = size;
        FontFamily = semibold ? ShadTheme.FontSemibold : ShadTheme.FontRegular;
        this.SetToken(TextColorProperty, token);
    }
}

public enum TypographyKind
{
    H1,
    H2,
    H3,
    H4,
    P,
    Lead,
    Large,
    Small,
    Muted
}
