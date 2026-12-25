using PdfTricc.UI.Themes;
using Microsoft.Maui.Controls.Shapes;

namespace PdfTricc.UI.Controls;

public enum ChartKind
{
    Bar,
    Line,
    Area,
    Pie,
    Donut
}

public class ChartSeries
{
    public string Name { get; set; } = string.Empty;

    public List<double> Values { get; set; } = [];

    public ShadToken Color { get; set; } = ShadToken.Chart1;
}

public class ShadChart : GraphicsView
{
    public static readonly BindableProperty KindProperty =
        BindableProperty.Create(nameof(Kind), typeof(ChartKind), typeof(ShadChart), ChartKind.Bar,
            propertyChanged: (b, _, _) => ((ShadChart)b).Refresh());

    private readonly ChartDrawable _drawable = new();

    public ShadChart()
    {
        HeightRequest = 240;
        Drawable = _drawable;
        Series.CollectionChanged += (_, _) => Refresh();
        Labels.CollectionChanged += (_, _) => Refresh();
    }

    public System.Collections.ObjectModel.ObservableCollection<ChartSeries> Series { get; } = [];

    public System.Collections.ObjectModel.ObservableCollection<string> Labels { get; } = [];

    public ChartKind Kind
    {
        get => (ChartKind)GetValue(KindProperty);
        set => SetValue(KindProperty, value);
    }

    public void Refresh()
    {
        _drawable.Kind = Kind;
        _drawable.Series = Series.ToList();
        _drawable.Labels = Labels.ToList();
        Invalidate();
    }

    protected override void OnPropertyChanged(string? propertyName = null)
    {
        base.OnPropertyChanged(propertyName);
        if (propertyName == nameof(Window))
        {
            Application.Current!.RequestedThemeChanged -= OnTheme;
            Application.Current.RequestedThemeChanged += OnTheme;
        }
    }

    private void OnTheme(object? sender, AppThemeChangedEventArgs e) => Invalidate();

    private sealed class ChartDrawable : IDrawable
    {
        public ChartKind Kind { get; set; }

        public List<ChartSeries> Series { get; set; } = [];

        public List<string> Labels { get; set; } = [];

        public void Draw(ICanvas canvas, RectF rect)
        {
            if (Series.Count == 0)
            {
                return;
            }

            if (Kind is ChartKind.Pie or ChartKind.Donut)
            {
                DrawPie(canvas, rect);
                return;
            }

            DrawCartesian(canvas, rect);
        }

        private void DrawCartesian(ICanvas canvas, RectF rect)
        {
            const float left = 40;
            const float bottom = 28;
            const float top = 8;
            var plot = new RectF(rect.X + left, rect.Y + top, rect.Width - left - 8, rect.Height - top - bottom);
            var max = Series.SelectMany(s => s.Values).DefaultIfEmpty(1).Max();
            max = max <= 0 ? 1 : Nice(max);
            var count = Series.Max(s => s.Values.Count);
            if (count == 0)
            {
                return;
            }

            var grid = ShadTheme.Current(ShadToken.Border);
            var text = ShadTheme.Current(ShadToken.MutedForeground);
            canvas.FontSize = 11;
            canvas.FontColor = text;
            for (var i = 0; i <= 4; i++)
            {
                var y = plot.Bottom - plot.Height * i / 4f;
                canvas.StrokeColor = grid;
                canvas.StrokeSize = 1;
                canvas.DrawLine(plot.Left, y, plot.Right, y);
                canvas.DrawString((max * i / 4).ToString("0.##"), rect.X, y - 7, left - 6, 14, HorizontalAlignment.Right, VerticalAlignment.Center);
            }

            var slot = plot.Width / count;
            for (var i = 0; i < count && i < Labels.Count; i++)
            {
                canvas.DrawString(Labels[i], plot.Left + slot * i, plot.Bottom + 6, slot, 16, HorizontalAlignment.Center, VerticalAlignment.Top);
            }

            for (var s = 0; s < Series.Count; s++)
            {
                var series = Series[s];
                var color = ShadTheme.Current(series.Color);
                if (Kind == ChartKind.Bar)
                {
                    var barWidth = slot * 0.7f / Series.Count;
                    for (var i = 0; i < series.Values.Count; i++)
                    {
                        var h = (float)(series.Values[i] / max) * plot.Height;
                        var x = plot.Left + slot * i + slot * 0.15f + barWidth * s;
                        canvas.FillColor = color;
                        canvas.FillRoundedRectangle(x, plot.Bottom - h, barWidth - 2, h, 4);
                    }

                    continue;
                }

                var path = new PathF();
                for (var i = 0; i < series.Values.Count; i++)
                {
                    var x = plot.Left + slot * i + slot / 2;
                    var y = plot.Bottom - (float)(series.Values[i] / max) * plot.Height;
                    if (i == 0)
                    {
                        path.MoveTo(x, y);
                    }
                    else
                    {
                        path.LineTo(x, y);
                    }
                }

                if (Kind == ChartKind.Area && series.Values.Count > 1)
                {
                    var area = new PathF(path);
                    area.LineTo(plot.Left + slot * (series.Values.Count - 1) + slot / 2, plot.Bottom);
                    area.LineTo(plot.Left + slot / 2, plot.Bottom);
                    area.Close();
                    canvas.FillColor = color.WithAlpha(0.25f);
                    canvas.FillPath(area);
                }

                canvas.StrokeColor = color;
                canvas.StrokeSize = 2;
                canvas.DrawPath(path);
                for (var i = 0; i < series.Values.Count; i++)
                {
                    var x = plot.Left + slot * i + slot / 2;
                    var y = plot.Bottom - (float)(series.Values[i] / max) * plot.Height;
                    canvas.FillColor = color;
                    canvas.FillCircle(x, y, 3);
                }
            }
        }

        private void DrawPie(ICanvas canvas, RectF rect)
        {
            var values = Series[0].Values;
            var total = values.Sum();
            if (total <= 0)
            {
                return;
            }

            var size = Math.Min(rect.Width, rect.Height) - 8;
            var cx = rect.Center.X;
            var cy = rect.Center.Y;
            var radius = size / 2;
            var start = -90f;
            var tokens = new[] { ShadToken.Chart1, ShadToken.Chart2, ShadToken.Chart3, ShadToken.Chart4, ShadToken.Chart5 };
            for (var i = 0; i < values.Count; i++)
            {
                var sweep = (float)(values[i] / total * 360);
                var path = new PathF();
                path.MoveTo(cx, cy);
                var steps = Math.Max(2, (int)(sweep / 3));
                for (var s = 0; s <= steps; s++)
                {
                    var angle = (start + sweep * s / steps) * Math.PI / 180;
                    path.LineTo(cx + radius * (float)Math.Cos(angle), cy + radius * (float)Math.Sin(angle));
                }

                path.Close();
                canvas.FillColor = ShadTheme.Current(tokens[i % tokens.Length]);
                canvas.FillPath(path);
                canvas.StrokeColor = ShadTheme.Current(ShadToken.Background);
                canvas.StrokeSize = 2;
                canvas.DrawPath(path);
                start += sweep;
            }

            if (Kind == ChartKind.Donut)
            {
                canvas.FillColor = ShadTheme.Current(ShadToken.Background);
                canvas.FillCircle(cx, cy, radius * 0.6f);
            }
        }

        private static double Nice(double value)
        {
            var exponent = Math.Pow(10, Math.Floor(Math.Log10(value)));
            var fraction = value / exponent;
            var nice = fraction <= 1 ? 1 : fraction <= 2 ? 2 : fraction <= 5 ? 5 : 10;
            return nice * exponent;
        }
    }
}

public class ChartLegend : HorizontalStackLayout
{
    public ChartLegend()
    {
        Spacing = 16;
    }

    public void SetSeries(IEnumerable<ChartSeries> series)
    {
        Children.Clear();
        foreach (var item in series)
        {
            var dot = new BoxView { WidthRequest = 10, HeightRequest = 10, CornerRadius = 2, VerticalOptions = LayoutOptions.Center };
            dot.SetToken(BoxView.ColorProperty, item.Color);
            Children.Add(new HorizontalStackLayout { Spacing = 6, Children = { dot, Shad.Text(item.Name, 13, false, ShadToken.MutedForeground) } });
        }
    }
}
