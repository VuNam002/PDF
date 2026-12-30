using PdfTricc.UI.Themes;
using Microsoft.Maui.Controls.Shapes;

namespace PdfTricc.UI.Controls;

public class Card : Border
{
    public Card()
    {
        Padding = new Thickness(24);
        StrokeThickness = ShadTheme.Hairline;
        StrokeShape = new RoundRectangle { CornerRadius = 8 };
        this.SetThemeColor(BackgroundColorProperty, ShadcnColors.Card, ShadcnColors.DarkCard);
        this.SetThemeBrush(StrokeProperty, ShadcnColors.Border, ShadcnColors.DarkBorder);
        Shadow = new Shadow
        {
            Brush = new SolidColorBrush(Colors.Black),
            Opacity = 0.05f,
            Radius = 2,
            Offset = new Point(0, 1)
        };
    }
}
