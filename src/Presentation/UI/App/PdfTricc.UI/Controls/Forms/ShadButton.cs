using PdfTricc.UI.Themes;

namespace PdfTricc.UI.Controls;

public class ShadButton : Button
{
    public static readonly BindableProperty VariantProperty =
        BindableProperty.Create(nameof(Variant), typeof(ButtonVariant), typeof(ShadButton), ButtonVariant.Default,
            propertyChanged: (b, _, _) => ((ShadButton)b).ApplyColors());

    public static readonly BindableProperty SizeProperty =
        BindableProperty.Create(nameof(Size), typeof(ButtonSize), typeof(ShadButton), ButtonSize.Default,
            propertyChanged: (b, _, _) => ((ShadButton)b).ApplySize());

    public static readonly BindableProperty AccentColorProperty =
        BindableProperty.Create(nameof(AccentColor), typeof(Color), typeof(ShadButton), null,
            propertyChanged: (b, _, _) => ((ShadButton)b).ApplyColors());

    private bool _hover;

    public ShadButton()
    {
        FontFamily = ShadTheme.FontSemibold;
        Pressed += (_, _) =>
        {
            if (ShrinksOnPress)
            {
                Motion.Press(this, down: true);
            }
        };
        Released += (_, _) => Motion.Press(this, down: false);
        Shad.OnHover(this, hover =>
        {
            _hover = hover;
            if (!hover && Scale < 1)
            {
                Motion.Press(this, down: false); // kéo chuột ra ngoài rồi mới nhả
            }

            ApplyColors();
        });
        ApplySize();
        ApplyColors();
    }

    /// <summary>Lún xuống khi bấm. Nút to nằm ngang như tab thì đừng, nhìn như bị giật.</summary>
    protected virtual bool ShrinksOnPress => true;

    public ButtonVariant Variant
    {
        get => (ButtonVariant)GetValue(VariantProperty);
        set => SetValue(VariantProperty, value);
    }

    /// <summary>Màu riêng cho chữ/icon (ví dụ icon vàng); mặc định theo kiểu nút.</summary>
    public Color? AccentColor
    {
        get => (Color?)GetValue(AccentColorProperty);
        set => SetValue(AccentColorProperty, value);
    }

    public ButtonSize Size
    {
        get => (ButtonSize)GetValue(SizeProperty);
        set => SetValue(SizeProperty, value);
    }

    protected override void OnPropertyChanged(string? propertyName = null)
    {
        base.OnPropertyChanged(propertyName);
        if (propertyName == IsEnabledProperty.PropertyName)
        {
            Opacity = IsEnabled ? 1 : 0.5;
        }
    }

    private void ApplySize()
    {
        switch (Size)
        {
            case ButtonSize.Sm:
                CornerRadius = 16; // bo tròn hai đầu
                FontSize = 13;
                Padding = new Thickness(12, 4);
                MinimumHeightRequest = 32;
                break;
            case ButtonSize.Lg:
                CornerRadius = 20;
                FontSize = 14;
                Padding = new Thickness(32, 10);
                MinimumHeightRequest = 40;
                break;
            case ButtonSize.Icon:
                CornerRadius = 8;
                FontSize = 14;
                Padding = new Thickness(0);
                WidthRequest = 36;
                HeightRequest = 36;
                break;
            default:
                CornerRadius = 18;
                FontSize = 14;
                Padding = new Thickness(16, 8);
                MinimumHeightRequest = 36;
                break;
        }
    }

    protected virtual void ApplyColors()
    {
        (ShadToken? background, ShadToken? hover, ShadToken foreground, ShadToken? border) colors = Variant switch
        {
            ButtonVariant.Secondary => (ShadToken.Secondary, ShadToken.SecondaryHover, ShadToken.SecondaryForeground, null),
            ButtonVariant.Outline => (ShadToken.Background, ShadToken.Hover, ShadToken.Foreground, ShadToken.Input),
            ButtonVariant.Ghost => (null, ShadToken.Hover, ShadToken.Foreground, null),
            ButtonVariant.Destructive => (ShadToken.Destructive, ShadToken.DestructiveHover, ShadToken.DestructiveForeground, null),
            ButtonVariant.Link => (null, null, ShadToken.Primary, null),
            _ => (ShadToken.Primary, ShadToken.PrimaryHover, ShadToken.PrimaryForeground, null)
        };

        var (background, hover, foreground, border) = colors;
        var current = _hover && hover is not null ? hover : background;
        if (current is ShadToken token)
        {
            this.SetToken(BackgroundColorProperty, token);
        }
        else
        {
            this.SetTransparent(BackgroundColorProperty);
        }

        if (AccentColor is { } accent)
        {
            TextColor = accent;
        }
        else
        {
            this.SetToken(TextColorProperty, foreground);
        }

        if (border is ShadToken borderToken)
        {
            BorderWidth = ShadTheme.Hairline;
            this.SetToken(BorderColorProperty, borderToken);
        }
        else
        {
            BorderWidth = 0;
            this.SetTransparent(BorderColorProperty);
        }
    }
}
