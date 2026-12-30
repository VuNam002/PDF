using PdfTricc.UI.Themes;

namespace PdfTricc.UI.Controls;

/// <summary>Vòng tiến độ: vành xám nhạt và cung màu xanh dương chạy theo chiều kim đồng hồ từ đỉnh, theo <see cref="Progress"/> từ 0 đến 1.</summary>
public sealed class ProgressRing : GraphicsView, IDrawable
{
    public static readonly BindableProperty ProgressProperty =
        BindableProperty.Create(nameof(Progress), typeof(double), typeof(ProgressRing), 0d,
            propertyChanged: (b, _, _) => ((ProgressRing)b).Invalidate());

    public static readonly BindableProperty ThicknessProperty =
        BindableProperty.Create(nameof(Thickness), typeof(double), typeof(ProgressRing), 3d,
            propertyChanged: (b, _, _) => ((ProgressRing)b).Invalidate());

    public static readonly BindableProperty ColorTokenProperty =
        BindableProperty.Create(nameof(ColorToken), typeof(ShadToken), typeof(ProgressRing), ShadToken.Primary,
            propertyChanged: (b, _, _) => ((ProgressRing)b).Invalidate());

    public ProgressRing()
    {
        Drawable = this;
        WidthRequest = 120;
        HeightRequest = 120;
        SizeChanged += (_, _) => Invalidate();
        Loaded += (_, _) => Invalidate();
        HandlerChanged += (_, _) => Invalidate();
        if (Application.Current is { } app)
        {
            app.RequestedThemeChanged += (_, _) => Invalidate();
        }
    }

    protected override void OnPropertyChanged(string? propertyName = null)
    {
        base.OnPropertyChanged(propertyName);
        if (propertyName == IsVisibleProperty.PropertyName)
        {
            Invalidate();
            Dispatcher.Dispatch(Invalidate);
        }
    }

    public double Progress
    {
        get => (double)GetValue(ProgressProperty);
        set => SetValue(ProgressProperty, value);
    }

    public double Thickness
    {
        get => (double)GetValue(ThicknessProperty);
        set => SetValue(ThicknessProperty, value);
    }

    public ShadToken ColorToken
    {
        get => (ShadToken)GetValue(ColorTokenProperty);
        set => SetValue(ColorTokenProperty, value);
    }

    public void Draw(ICanvas canvas, RectF dirtyRect)
    {
        var t = (float)Thickness;
        var size = Math.Min(dirtyRect.Width, dirtyRect.Height) - t;
        var x = (dirtyRect.Width - size) / 2;
        var y = (dirtyRect.Height - size) / 2;

        canvas.StrokeSize = t;
        canvas.StrokeLineCap = LineCap.Round;
        canvas.StrokeColor = ShadTheme.Current(ShadToken.Border);
        canvas.DrawEllipse(x, y, size, size);

        var p = Math.Clamp(Progress, 0, 1);
        if (p <= 0)
        {
            return;
        }

        canvas.StrokeColor = ShadTheme.Current(ColorToken);
        if (p >= 0.999)
        {
            canvas.DrawEllipse(x, y, size, size);
        }
        else
        {
            canvas.DrawArc(x, y, size, size, 90, (float)(90 - 360 * p), true, false);
        }
    }
}
