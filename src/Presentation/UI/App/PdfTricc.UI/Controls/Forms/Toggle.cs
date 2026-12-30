using PdfTricc.UI.Themes;

namespace PdfTricc.UI.Controls;

public class Toggle : Button
{
    public static readonly BindableProperty IsOnProperty =
        BindableProperty.Create(nameof(IsOn), typeof(bool), typeof(Toggle), false, BindingMode.TwoWay,
            propertyChanged: (b, _, _) => ((Toggle)b).ApplyColors());

    public static readonly BindableProperty IsOutlineProperty =
        BindableProperty.Create(nameof(IsOutline), typeof(bool), typeof(Toggle), false,
            propertyChanged: (b, _, _) => ((Toggle)b).ApplyColors());

    private bool _hover;

    public Toggle()
    {
        CornerRadius = 6;
        FontFamily = ShadTheme.FontSemibold;
        FontSize = 14;
        Padding = new Thickness(10, 6);
        MinimumHeightRequest = 36;
        MinimumWidthRequest = 36;
        Clicked += (_, _) => IsOn = !IsOn;
        Shad.OnHover(this, hover =>
        {
            _hover = hover;
            ApplyColors();
        });
        ApplyColors();
    }

    public event EventHandler<bool>? Toggled;

    public bool IsOn
    {
        get => (bool)GetValue(IsOnProperty);
        set => SetValue(IsOnProperty, value);
    }

    public bool IsOutline
    {
        get => (bool)GetValue(IsOutlineProperty);
        set => SetValue(IsOutlineProperty, value);
    }

    protected override void OnPropertyChanged(string? propertyName = null)
    {
        base.OnPropertyChanged(propertyName);
        if (propertyName == IsOnProperty.PropertyName)
        {
            Toggled?.Invoke(this, IsOn);
        }
    }

    private void ApplyColors()
    {
        if (IsOn || _hover)
        {
            this.SetToken(BackgroundColorProperty, ShadToken.Accent);
            this.SetToken(TextColorProperty, IsOn ? ShadToken.AccentForeground : ShadToken.MutedForeground);
        }
        else
        {
            this.SetTransparent(BackgroundColorProperty);
            this.SetToken(TextColorProperty, ShadToken.Foreground);
        }

        BorderWidth = IsOutline ? ShadTheme.Hairline : 0;
        if (IsOutline)
        {
            this.SetToken(BorderColorProperty, ShadToken.Input);
        }
        else
        {
            this.SetTransparent(BorderColorProperty);
        }
    }
}
