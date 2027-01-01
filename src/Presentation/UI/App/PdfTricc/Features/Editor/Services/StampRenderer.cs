#if WINDOWS
using System.Numerics;
using Microsoft.Graphics.Canvas;
using Microsoft.Graphics.Canvas.Geometry;
using Microsoft.Graphics.Canvas.Text;
using PdfTricc.Application.Common.Models;

namespace PdfTricc.Features.Editor.Services;

/// <summary>Vẽ con dấu thành hình nền trong suốt. Hình xem trước và hình đóng lên trang cùng một cách vẽ.</summary>
internal static class StampRenderer
{
    public const double PrintScale = 6; // khoảng 430 dpi, in ra vẫn nét
    public const double PreviewScale = 3;

    private const float Stroke = 2.4f;
    private const float Padding = 11;
    private const float AutoSize = 19;
    private const float AutoCircle = 112;
    private const float WidestCircle = 190;
    private const float Readable = 7; // dấu tròn tự to ra tới khi chữ đạt cỡ này
    private const float Widest = 270; // tự chọn cỡ chữ: dài hơn thì thu chữ lại
    private const float Limit = 560;
    private const float LineHeight = 1.4f;

    /// <param name="scale">Số điểm ảnh cho mỗi điểm (1/72 inch).</param>
    public static PdfPicture Draw(CustomStamp stamp, DateTime now, double scale)
    {
        var device = CanvasDevice.GetSharedDevice(forceSoftwareRenderer: true); // hình nhỏ; không lo mất card đồ hoạ giữa chừng
        var texts = stamp.Texts(now);
        var widths = texts.Select(t => Measure(device, stamp, t, 100) / 100).ToArray(); // bề ngang khi cỡ chữ là 1
        var (width, height, lines) = stamp.Shape == StampShape.Circle ? Circle(widths, (float?)stamp.Size) : Box(stamp.Shape, widths, (float?)stamp.Size);

        using var target = new CanvasRenderTarget(device, width, height, (float)(96 * scale));
        using (var session = target.CreateDrawingSession())
        {
            session.Clear(global::Windows.UI.Color.FromArgb(0, 0, 0, 0));
            session.TextAntialiasing = CanvasTextAntialiasing.Grayscale; // ClearType cần nền đặc
            var color = global::Windows.UI.Color.FromArgb(255, (byte)(stamp.Color >> 16), (byte)(stamp.Color >> 8), (byte)stamp.Color);
            DrawFrame(session, stamp.Shape, width, height, lines.Length, color);
            for (var i = 0; i < lines.Length; i++)
            {
                using var layout = Layout(device, stamp, texts[i], lines[i].Size);
                var box = layout.LayoutBounds;
                session.DrawTextLayout(layout, lines[i].X - (float)(box.X + box.Width / 2), lines[i].Y - (float)(box.Y + box.Height / 2), color);
            }
        }

        var pixels = target.GetPixelBytes();
        for (var i = 0; i < pixels.Length; i += 4)
        {
            // Win2D nhân sẵn độ trong suốt vào màu; PDF cần màu gốc.
            if (pixels[i + 3] is > 0 and < 255 and var alpha)
            {
                for (var c = 0; c < 3; c++)
                {
                    pixels[i + c] = (byte)Math.Min(255, pixels[i + c] * 255 / alpha);
                }
            }
        }

        var size = target.SizeInPixels;
        return new PdfPicture((int)size.Width, (int)size.Height, pixels, new PdfRect(0, 0, width, height));
    }

    private static CanvasTextLayout Layout(CanvasDevice device, CustomStamp stamp, string text, float size)
    {
        using var format = new CanvasTextFormat
        {
            FontFamily = stamp.Family,
            FontSize = size,
            FontWeight = new global::Windows.UI.Text.FontWeight(700),
            FontStyle = stamp.Italic ? global::Windows.UI.Text.FontStyle.Italic : global::Windows.UI.Text.FontStyle.Normal,
            WordWrapping = CanvasWordWrapping.NoWrap,
        };
        return new CanvasTextLayout(device, text, format, 0, 0);
    }

    private static float Measure(CanvasDevice device, CustomStamp stamp, string text, float size)
    {
        using var layout = Layout(device, stamp, text, size);
        return (float)layout.LayoutBounds.Width;
    }

    private static (float Width, float Height, (float X, float Y, float Size)[] Lines) Box(StampShape shape, float[] widths, float? wanted)
    {
        var size = wanted ?? AutoSize;
        var height = Math.Max(1, widths.Length) * size * LineHeight + Padding;
        var (left, right) = Insets(shape, height);
        var text = Math.Clamp(widths.DefaultIfEmpty(0).Max() * size, 70, (wanted is null ? Widest : Limit) - left - right);
        var width = text + left + right + 2 * Padding;
        return (width, height, [.. widths.Select((w, i) => (left + Padding + text / 2, height / 2 + (i - (widths.Length - 1) / 2f) * size * LineHeight, Fit(w, text, size)))]);
    }

    private static float Fit(float width, float room, float size) => width * size > room ? Math.Max(1, room / width) : size;

    /// <summary>Chỗ của mũi nhọn và khấc ở hai đầu, chữ không được lấn vào.</summary>
    private static (float Left, float Right) Insets(StampShape shape, float height)
    {
        var tip = Tip(height);
        return shape switch
        {
            StampShape.ArrowRight => (0, tip * 0.6f),
            StampShape.ArrowLeft => (tip * 0.6f, 0),
            StampShape.NotchRight or StampShape.NotchLeft => (tip * 0.8f, tip * 0.8f),
            _ => (0, 0),
        };
    }

    private static float Tip(float height) => Math.Min(height * 0.4f, 24);

    /// <summary>Các dòng chia đều chiều cao, mỗi dòng chỉ rộng bằng dây cung ở chỗ của nó.</summary>
    private static (float Width, float Height, (float X, float Y, float Size)[] Lines) Circle(float[] widths, float? wanted)
    {
        (float[] At, float Most) = widths.Length switch
        {
            3 => (new[] { -0.58f, 0, 0.58f }, 0.36f),
            2 => (new[] { -0.4f, 0.4f }, 0.42f),
            _ => (new[] { 0f }, 0.6f),
        };

        for (var across = AutoCircle; ; across += 8)
        {
            var radius = across / 2;
            var sizes = widths.Select((w, i) => Largest(w, At[i] * radius, radius)).ToArray();
            if (sizes.All(s => s >= (wanted ?? Readable)) || across >= (wanted is null ? WidestCircle : Limit))
            {
                return (across, across, [.. sizes.Select((s, i) => (radius, radius + At[i] * radius, Math.Min(s, wanted ?? s)))]);
            }
        }

        float Largest(float width, float y, float radius)
        {
            var (low, high) = (1f, Most * radius / 1.1f);
            for (var step = 0; step < 20; step++)
            {
                var size = (low + high) / 2;
                var far = Math.Abs(y) + size * 0.42f; // mép xa tâm nhất của chữ
                var chord = far < radius ? 2 * MathF.Sqrt(radius * radius - far * far) - 2 * Stroke - 6 : 0;
                (low, high) = width * size <= chord ? (size, high) : (low, size);
            }

            return low;
        }
    }

    private static void DrawFrame(CanvasDrawingSession session, StampShape shape, float width, float height, int lines, global::Windows.UI.Color color)
    {
        const float half = Stroke / 2 + 0.3f;
        var (right, bottom, tip) = (width - half, height - half, Tip(height));
        switch (shape)
        {
            case StampShape.Circle:
                var radius = width / 2;
                session.DrawCircle(radius, radius, radius - half, color, Stroke);
                foreach (var at in lines switch { 2 => new[] { 0f }, 3 => [-0.29f, 0.29f], _ => [] })
                {
                    var reach = (radius - half) * MathF.Sqrt(1 - at * at);
                    session.DrawLine(radius - reach, radius + at * radius, radius + reach, radius + at * radius, color, Stroke * 0.8f);
                }

                return;
            case StampShape.Rounded:
                session.DrawRoundedRectangle(half, half, right - half, bottom - half, 6, 6, color, Stroke);
                return;
        }

        var middle = height / 2;
        Vector2[] points = shape switch
        {
            StampShape.ArrowRight => [new(half, half), new(right - tip, half), new(right - 0.5f, middle), new(right - tip, bottom), new(half, bottom)],
            StampShape.ArrowLeft => [new(right, half), new(half + tip, half), new(half + 0.5f, middle), new(half + tip, bottom), new(right, bottom)],
            StampShape.NotchRight => [new(half, half), new(right - tip, half), new(right - 0.5f, middle), new(right - tip, bottom), new(half, bottom), new(half + tip, middle)],
            StampShape.NotchLeft => [new(right, half), new(half + tip, half), new(half + 0.5f, middle), new(half + tip, bottom), new(right, bottom), new(right - tip, middle)],
            _ => [new(half, half), new(right, half), new(right, bottom), new(half, bottom)],
        };
        using var outline = CanvasGeometry.CreatePolygon(session, points);
        using var style = new CanvasStrokeStyle { LineJoin = CanvasLineJoin.Round };
        session.DrawGeometry(outline, 0, 0, color, Stroke, style);
    }
}
#endif
