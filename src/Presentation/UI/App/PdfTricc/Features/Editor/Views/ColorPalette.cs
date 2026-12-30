using PdfTricc.UI.Controls;
using PdfTricc.UI.Themes;

namespace PdfTricc.Features.Editor.Views;

/// <summary>Bảng màu xếp như của Excel: màu chủ đề kèm các mức nhạt, đậm, rồi hàng màu chuẩn.</summary>
internal static class ColorPalette
{
    /// <summary>Bề rộng khung chứa, đã tính lề.</summary>
    public const double PanelWidth = 10 * Cell + 30;

    private const double Cell = 20;

    private static readonly int[] Standard = [0xC00000, 0xFF0000, 0xFFC000, 0xFFFF00, 0x92D050, 0x00B050, 0x00B0F0, 0x0070C0, 0x002060, 0x7030A0];

    // Mức dương là pha với trắng, âm là pha với đen.
    private static readonly double[] Usual = [0, 0.8, 0.6, 0.4, -0.25, -0.5];

    private static readonly (int Color, double[] Levels)[] Theme =
    [
        (0xFFFFFF, [0, -0.05, -0.15, -0.25, -0.35, -0.5]),
        (0x000000, [0, 0.5, 0.35, 0.25, 0.15, 0.05]),
        (0xE7E6E6, [0, -0.1, -0.25, -0.5, -0.75, -0.9]),
        (0x44546A, Usual), (0x4472C4, Usual), (0xED7D31, Usual), (0xA5A5A5, Usual), (0xFFC000, Usual), (0x5B9BD5, Usual), (0x70AD47, Usual),
    ];

    /// <param name="none">Tên của lựa chọn đầu bảng, trả về null khi chọn: “Tự động” hoặc “Bỏ tô”.</param>
    public static View Build(string none, Action<int?> pick)
    {
        var clear = new ShadButton { Text = none, Variant = ButtonVariant.Ghost, FontFamily = ShadTheme.FontRegular, FontSize = 12, Padding = new Thickness(6, 0), HeightRequest = 28, MinimumHeightRequest = 28, HorizontalOptions = LayoutOptions.Fill };
        clear.Clicked += (_, _) => pick(null);
        var theme = new Grid();
        for (var row = 0; row < Usual.Length; row++)
        {
            theme.RowDefinitions.Add(new RowDefinition(row == 0 ? Cell + 4 : Cell - 3)); // hàng màu gốc tách khỏi các mức nhạt, đậm
        }

        for (var column = 0; column < Theme.Length; column++)
        {
            theme.ColumnDefinitions.Add(new ColumnDefinition(Cell));
            for (var row = 0; row < Usual.Length; row++)
            {
                theme.Add(Swatch(Mix(Theme[column].Color, Theme[column].Levels[row]), row == 0, pick), column, row);
            }
        }

        var standard = new HorizontalStackLayout();
        foreach (var color in Standard)
        {
            standard.Children.Add(Swatch(color, true, pick));
        }

        return new VerticalStackLayout { Spacing = 4, Children = { clear, Title("Màu chủ đề"), theme, Title("Màu chuẩn"), standard } };
    }

    private static Label Title(string text)
    {
        var label = new Label { Text = text, FontSize = 12, FontFamily = ShadTheme.FontSemibold, Margin = new Thickness(2, 4, 0, 0) };
        label.SetToken(Label.TextColorProperty, ShadToken.Foreground);
        return label;
    }

    private static Border Swatch(int color, bool separate, Action<int?> pick)
    {
        var swatch = new Border
        {
            WidthRequest = Cell - 4,
            HeightRequest = separate ? Cell - 4 : Cell - 3,
            HorizontalOptions = LayoutOptions.Center,
            VerticalOptions = LayoutOptions.Start,
            Margin = new Thickness(2, 0),
            StrokeThickness = ShadTheme.Hairline,
            BackgroundColor = Rgb(color),
        };
        swatch.SetTokenBrush(Border.StrokeProperty, ShadToken.Border);
        var pointer = new PointerGestureRecognizer();
        pointer.PointerEntered += (_, _) => swatch.Stroke = new SolidColorBrush(Color.FromRgb(0xF2, 0x94, 0x36)); // viền cam như Excel
        pointer.PointerExited += (_, _) => swatch.SetTokenBrush(Border.StrokeProperty, ShadToken.Border);
        swatch.GestureRecognizers.Add(pointer);
        var tap = new TapGestureRecognizer();
        tap.Tapped += (_, _) => pick(color);
        swatch.GestureRecognizers.Add(tap);
        return swatch;
    }

    public static Color Rgb(int color) => Color.FromRgb(color >> 16 & 255, color >> 8 & 255, color & 255);

    private static int Mix(int color, double level)
    {
        int Part(int shift)
        {
            var value = color >> shift & 255;
            return (int)Math.Round(level < 0 ? value * (1 + level) : value + (255 - value) * level) << shift;
        }

        return Part(16) | Part(8) | Part(0);
    }
}
