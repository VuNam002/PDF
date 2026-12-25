using PdfTricc.Application.Common.Models;
using static PdfTricc.Infrastructure.Pdf.PdfiumNative;

namespace PdfTricc.Infrastructure.Pdf;

/// <summary>Vẽ khung, elip, đường, mũi tên, nét bút, bảng, tô sáng. Mỗi hình là một đối tượng nên chọn, kéo, xoá được cả hình.</summary>
internal static class PdfiumShapes
{
    private const double Round = 0.5522847498; // độ dài tay nắm để bốn cung Bézier thành hình tròn

    /// <param name="toPage">Đổi toạ độ màn hình ra toạ độ trong file.</param>
    public static IntPtr Build(PdfShape shape, Matrix toPage)
    {
        if (shape.Points.Count == 0)
        {
            throw new ArgumentException("Hình không có điểm nào.", nameof(shape));
        }

        var (first, last) = (shape.Points[0], shape.Points[^1]);
        var (x1, y1, x2, y2) = (Math.Min(first.X, last.X), Math.Min(first.Y, last.Y), Math.Max(first.X, last.X), Math.Max(first.Y, last.Y));
        var path = IntPtr.Zero;
        void Move(double x, double y)
        {
            var (px, py) = toPage.Map(x, y);
            if (path == IntPtr.Zero)
            {
                path = FPDFPageObj_CreateNewPath((float)px, (float)py);
            }
            else
            {
                FPDFPath_MoveTo(path, (float)px, (float)py);
            }
        }

        void Line(double x, double y)
        {
            var (px, py) = toPage.Map(x, y);
            FPDFPath_LineTo(path, (float)px, (float)py);
        }

        void Curve(double ax, double ay, double bx, double by, double x, double y)
        {
            var (a, b, c) = (toPage.Map(ax, ay), toPage.Map(bx, by), toPage.Map(x, y));
            FPDFPath_BezierTo(path, (float)a.X, (float)a.Y, (float)b.X, (float)b.Y, (float)c.X, (float)c.Y);
        }

        void Box()
        {
            Move(x1, y1);
            Line(x2, y1);
            Line(x2, y2);
            Line(x1, y2);
            FPDFPath_Close(path);
        }

        var fill = shape.Fill;
        switch (shape.Kind)
        {
            case PdfShapeKind.Rectangle:
                Box();
                break;

            case PdfShapeKind.Ellipse:
                var (cx, cy, rx, ry) = ((x1 + x2) / 2, (y1 + y2) / 2, (x2 - x1) / 2, (y2 - y1) / 2);
                Move(cx + rx, cy);
                Curve(cx + rx, cy + ry * Round, cx + rx * Round, cy + ry, cx, cy + ry);
                Curve(cx - rx * Round, cy + ry, cx - rx, cy + ry * Round, cx - rx, cy);
                Curve(cx - rx, cy - ry * Round, cx - rx * Round, cy - ry, cx, cy - ry);
                Curve(cx + rx * Round, cy - ry, cx + rx, cy - ry * Round, cx + rx, cy);
                FPDFPath_Close(path);
                break;

            case PdfShapeKind.Table:
                Box();
                for (var i = 1; i < shape.Rows; i++)
                {
                    var y = y1 + (y2 - y1) * i / shape.Rows;
                    Move(x1, y);
                    Line(x2, y);
                }

                for (var i = 1; i < shape.Columns; i++)
                {
                    var x = x1 + (x2 - x1) * i / shape.Columns;
                    Move(x, y1);
                    Line(x, y2);
                }

                break;

            case PdfShapeKind.Arrow:
                var length = Math.Max(0.01, Math.Sqrt(Math.Pow(last.X - first.X, 2) + Math.Pow(last.Y - first.Y, 2)));
                var (dx, dy) = ((last.X - first.X) / length, (last.Y - first.Y) / length);
                var head = Math.Min(length, 6 + 3 * shape.Width);
                var (bx, by) = (last.X - dx * head, last.Y - dy * head);
                Move(first.X, first.Y);
                Line(bx, by);
                Move(last.X, last.Y);
                Line(bx - dy * head * 0.4, by + dx * head * 0.4);
                Line(bx + dy * head * 0.4, by - dx * head * 0.4);
                FPDFPath_Close(path);
                fill = shape.Stroke;
                break;

            default:
                Move(first.X, first.Y);
                foreach (var point in shape.Points.Skip(1))
                {
                    Line(point.X, point.Y);
                }

                fill = null;
                break;
        }

        var alpha = (uint)Math.Clamp(Math.Round(shape.Opacity * 255), 0, 255);
        FPDFPath_SetDrawMode(path, fill is null ? 0 : 2, shape.Stroke is null ? 0 : 1);
        if (fill is { } inside)
        {
            FPDFPageObj_SetFillColor(path, (uint)inside >> 16 & 255, (uint)inside >> 8 & 255, (uint)inside & 255, alpha);
        }

        if (shape.Stroke is { } stroke)
        {
            FPDFPageObj_SetStrokeColor(path, (uint)stroke >> 16 & 255, (uint)stroke >> 8 & 255, (uint)stroke & 255, alpha);
            FPDFPageObj_SetStrokeWidth(path, (float)shape.Width);
            if (shape.Kind is PdfShapeKind.Pen or PdfShapeKind.Arrow) // góc nhọn thò ra ngoài khung mà PDFium tính
            {
                FPDFPageObj_SetLineCap(path, 1);
                FPDFPageObj_SetLineJoin(path, 1);
            }
        }

        if (shape.Multiply)
        {
            FPDFPageObj_SetBlendMode(path, "Multiply");
        }

        return path;
    }

    /// <summary>Các nét của một hình đang có trên trang, theo toạ độ màn hình, để biết bấm trúng hay không.</summary>
    public static IReadOnlyList<PdfPoint[]> Outline(IntPtr path, Matrix toDisplay)
    {
        const int far = 2000; // nét bút dài mấy cũng đủ
        FPDFPageObj_GetMatrix(path, out var matrix);
        var map = matrix.Then(toDisplay);
        var lines = new List<PdfPoint[]>();
        var line = new List<PdfPoint>();
        var curve = new List<PdfPoint>();
        for (var i = 0; i < Math.Min(far, FPDFPath_CountSegments(path)); i++)
        {
            var segment = FPDFPath_GetPathSegment(path, i);
            FPDFPathSegment_GetPoint(segment, out var x, out var y);
            var (dx, dy) = map.Map(x, y);
            var point = new PdfPoint(dx, dy);
            var type = FPDFPathSegment_GetType(segment);
            if (type == 2)
            {
                Flush();
                line.Add(point);
            }
            else if (type == 1)
            {
                curve.Add(point);
                if (curve.Count == 3)
                {
                    var from = line.Count > 0 ? line[^1] : curve[0];
                    for (var step = 1; step <= 8; step++)
                    {
                        var (t, u) = (step / 8.0, 1 - step / 8.0);
                        double At(double a, double b, double c, double d) => u * u * u * a + 3 * u * u * t * b + 3 * u * t * t * c + t * t * t * d;
                        line.Add(new PdfPoint(At(from.X, curve[0].X, curve[1].X, curve[2].X), At(from.Y, curve[0].Y, curve[1].Y, curve[2].Y)));
                    }

                    curve.Clear();
                }
            }
            else
            {
                line.Add(point);
            }

            if (FPDFPathSegment_GetClose(segment) != 0 && line.Count > 0)
            {
                line.Add(line[0]);
            }
        }

        Flush();
        return lines;

        void Flush()
        {
            if (line.Count > 1)
            {
                lines.Add([.. line]);
            }

            line.Clear();
        }
    }
}
