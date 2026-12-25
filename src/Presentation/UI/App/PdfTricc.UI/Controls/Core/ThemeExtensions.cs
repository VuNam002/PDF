namespace PdfTricc.UI.Controls;

internal static class ThemeExtensions
{
    public static void SetThemeColor(this BindableObject target, BindableProperty property, Color light, Color dark) =>
        target.SetAppThemeColor(property, light, dark);

    public static void SetThemeBrush(this BindableObject target, BindableProperty property, Color light, Color dark) =>
        target.SetAppTheme<Brush>(property, new SolidColorBrush(light), new SolidColorBrush(dark));
}
