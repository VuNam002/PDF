namespace PdfTricc.UI.Controls;

/// <summary>Biểu tượng bảng tính xanh lá vẽ bằng code: trang có lưới ô nhiều sắc xanh ở bên phải, thẻ xanh đậm chữ X trắng đè lên bên trái.</summary>
public sealed class ExcelGlyph : GraphicsView, IDrawable
{
    public ExcelGlyph(double size = 18)
    {
        Drawable = this;
        WidthRequest = size;
        HeightRequest = size;
        VerticalOptions = LayoutOptions.Center;
        InputTransparent = true;
    }

    public void Draw(ICanvas canvas, RectF dirtyRect)
    {
        var u = Math.Min(dirtyRect.Width, dirtyRect.Height) / 18f;
        var ox = (dirtyRect.Width - 18 * u) / 2;
        var oy = (dirtyRect.Height - 18 * u) / 2;
        float X(float v) => ox + v * u;
        float Y(float v) => oy + v * u;

        // Trang bên phải: lưới 2 cột x 4 hàng, các sắc xanh khác nhau như biểu tượng Excel.
        var shades = new[] { "#33C481", "#21A366", "#107C41", "#185C37" };
        for (var row = 0; row < 4; row++)
        {
            for (var col = 0; col < 2; col++)
            {
                var idx = (row + col) % 4;
                canvas.FillColor = Color.FromArgb(shades[idx]);
                canvas.FillRectangle(X(7 + col * 5.5f), Y(1.5f + row * 3.75f), 5.5f * u, 3.75f * u);
            }
        }

        // Thẻ xanh đậm bên trái.
        canvas.FillColor = Color.FromArgb("#107C41");
        canvas.FillRoundedRectangle(X(0.5f), Y(4), 10 * u, 10 * u, 1.6f * u);

        // Chữ X trắng.
        canvas.StrokeColor = Colors.White;
        canvas.StrokeSize = 1.9f * u;
        canvas.StrokeLineCap = LineCap.Round;
        canvas.DrawLine(X(3.2f), Y(6.7f), X(7.8f), Y(11.3f));
        canvas.DrawLine(X(7.8f), Y(6.7f), X(3.2f), Y(11.3f));
    }
}
