using PdfTricc.UI.Themes;
using Microsoft.Maui.Controls.Shapes;

namespace PdfTricc.UI.Controls;

public static class Shad
{
    public static Label Text(string? text, double size = 14, bool semibold = false, ShadToken color = ShadToken.Foreground)
    {
        var label = new Label
        {
            Text = text,
            FontSize = size,
            FontFamily = semibold ? ShadTheme.FontSemibold : ShadTheme.FontRegular,
            VerticalTextAlignment = TextAlignment.Center
        };
        label.SetToken(Label.TextColorProperty, color);
        return label;
    }

    /// <summary>Biểu tượng bất kỳ: ký tự font Lucide hoặc biểu tượng vẽ riêng trong <see cref="AppIcons"/>.</summary>
    public static View IconView(string icon, double size = 14, ShadToken color = ShadToken.Foreground) =>
        AppIcons.IsPicture(icon)
            ? new Image { Source = icon, WidthRequest = Math.Max(size, 18), HeightRequest = Math.Max(size, 18), VerticalOptions = LayoutOptions.Center, InputTransparent = true }
            : Icon(icon, size, color);

    public static Label Icon(string glyph, double size = 14, ShadToken color = ShadToken.Foreground)
    {
        var label = new Label
        {
            Text = glyph,
            FontSize = Math.Max(size * 1.25, 14),
            FontFamily = ShadTheme.FontIcon,
            VerticalTextAlignment = TextAlignment.Center,
            HorizontalTextAlignment = TextAlignment.Center
        };
        label.SetToken(Label.TextColorProperty, color);
        return label;
    }

    public static Border Surface(View? content, ShadToken background = ShadToken.Popover, double radius = 8, Thickness? padding = null)
    {
        var border = new Border
        {
            Content = content,
            Padding = padding ?? new Thickness(4),
            StrokeThickness = ShadTheme.Hairline,
            StrokeShape = new RoundRectangle { CornerRadius = radius },
            Shadow = new Shadow { Brush = new SolidColorBrush(Colors.Black), Opacity = 0.16f, Radius = 16, Offset = new Point(0, 4) }
        };
        border.SetToken(VisualElement.BackgroundColorProperty, background);
        border.SetTokenBrush(Border.StrokeProperty, ShadToken.Border);
        return border;
    }

    public static void OnTap(View view, Action action, bool secondary = false)
    {
        if (view is Button button && !secondary)
        {
            button.Clicked += (_, _) => action();
            return;
        }

        var tap = new TapGestureRecognizer { Buttons = secondary ? ButtonsMask.Secondary : ButtonsMask.Primary };
        tap.Tapped += (_, _) => action();
        view.GestureRecognizers.Add(tap);
    }

    public static void OnHover(View view, Action<bool> changed)
    {
        var pointer = new PointerGestureRecognizer();
        pointer.PointerEntered += (_, _) => changed(true);
        pointer.PointerExited += (_, _) => changed(false);
        view.GestureRecognizers.Add(pointer);
    }

    public static Border HoverRow(View content, Action onTap, Thickness? padding = null)
    {
        var row = new Border
        {
            Content = content,
            Padding = padding ?? new Thickness(8, 6),
            StrokeThickness = 0,
            StrokeShape = new RoundRectangle { CornerRadius = 6 },
            BackgroundColor = Colors.Transparent
        };
        OnHover(row, hover =>
        {
            if (hover)
            {
                row.SetToken(VisualElement.BackgroundColorProperty, ShadToken.Hover);
            }
            else
            {
                row.SetTransparent(VisualElement.BackgroundColorProperty);
            }
        });
        OnTap(row, onTap);
        return row;
    }
}
