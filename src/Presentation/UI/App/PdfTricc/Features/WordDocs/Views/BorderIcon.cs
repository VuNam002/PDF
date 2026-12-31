using PdfTricc.UI.Themes;

namespace PdfTricc.Features.WordDocs.Views;

/// <summary>Biểu tượng của một loại viền: khung chấm mờ, vạch nào có viền thì tô đậm, như menu Viền của Word.</summary>
internal static class BorderIcon
{
    private const float Size = 16;

    public static View Build(string kind) => new GraphicsView
    {
        Drawable = new Picture(kind, ShadTheme.IsDark), WidthRequest = Size, HeightRequest = Size, InputTransparent = true,
        HorizontalOptions = LayoutOptions.Center, VerticalOptions = LayoutOptions.Center,
    };

    private sealed class Picture(string kind, bool isDark) : IDrawable
    {
        public void Draw(ICanvas canvas, RectF area)
        {
            const float near = 1.5f, middle = 8.5f, far = 15.5f - 1;
            var (ink, faint) = isDark ? (ShadcnColors.DarkForeground, ShadcnColors.DarkMutedForeground) : (ShadcnColors.Foreground, ShadcnColors.MutedForeground);
            (string Side, float X1, float Y1, float X2, float Y2)[] lines =
            [
                ("top", near, near, far, near), ("bottom", near, far, far, far), ("left", near, near, near, far), ("right", far, near, far, far),
                ("insideH", near, middle - 0.5f, far, middle - 0.5f), ("insideV", middle - 0.5f, near, middle - 0.5f, far),
            ];
            (canvas.StrokeSize, canvas.StrokeColor, canvas.StrokeDashPattern) = (1, faint, [1, 1.5f]);
            foreach (var l in lines.Where(l => !IsOn(l.Side)))
            {
                canvas.DrawLine(l.X1, l.Y1, l.X2, l.Y2);
            }

            (canvas.StrokeSize, canvas.StrokeColor, canvas.StrokeDashPattern) = (1.5f, ink, null);
            foreach (var l in lines.Where(l => IsOn(l.Side)))
            {
                canvas.DrawLine(l.X1, l.Y1, l.X2, l.Y2);
            }

            if (kind == "tl2br")
            {
                canvas.DrawLine(near, near, far, far);
            }
            else if (kind == "tr2bl")
            {
                canvas.DrawLine(far, near, near, far);
            }
        }

        private bool IsOn(string side) => kind == side || kind == "all" || (side.StartsWith("inside", StringComparison.Ordinal) ? kind == "inside" : kind == "outside");
    }
}
