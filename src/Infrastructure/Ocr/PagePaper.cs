using PdfTricc.Application.Common.Models;

namespace PdfTricc.Infrastructure.Ocr;

/// <summary>
/// Làm nền giấy trắng đều trước khi đọc chữ. Ảnh chụp một bên sáng một bên tối mà không làm bước này thì mất hơn nửa số chữ.
/// </summary>
internal static class PagePaper
{
    /// <summary>Ảnh xám, một byte mỗi điểm.</summary>
    public static byte[] Whiten(PdfPicture picture, double dpi)
    {
        var (width, height, pixels) = (picture.Width, picture.Height, picture.Pixels);
        var gray = new byte[width * height];
        for (var i = 0; i < gray.Length; i++)
        {
            gray[i] = (byte)((pixels[i * 4] * 29 + pixels[i * 4 + 1] * 150 + pixels[i * 4 + 2] * 77) >> 8);
        }

        var cell = Math.Max(8, (int)(dpi / 6)); // khoảng 4 mm
        var (columns, rows) = ((width + cell - 1) / cell, (height + cell - 1) / cell);
        var light = Widest(Lightness(gray, width, height, cell, columns, rows), columns, rows);
        for (var y = 0; y < height; y++)
        {
            var (row, below) = Between(y, cell, rows);
            for (var x = 0; x < width; x++)
            {
                var (column, right) = Between(x, cell, columns);
                float At(int r) => light[r * columns + column] * (1 - right) + light[r * columns + Math.Min(column + 1, columns - 1)] * right;
                var paper = At(row) * (1 - below) + At(Math.Min(row + 1, rows - 1)) * below;
                gray[y * width + x] = (byte)Math.Min(255, gray[y * width + x] * 255 / Math.Max(1, paper));
            }
        }

        return gray;
    }

    /// <summary>Độ sáng của giấy ở từng ô: mức mà 80% điểm ảnh trong ô không sáng hơn.</summary>
    private static byte[] Lightness(byte[] gray, int width, int height, int cell, int columns, int rows)
    {
        var result = new byte[columns * rows];
        var counts = new int[256];
        for (var row = 0; row < rows; row++)
        {
            for (var column = 0; column < columns; column++)
            {
                Array.Clear(counts);
                var total = 0;
                for (var y = row * cell; y < Math.Min(height, (row + 1) * cell); y++)
                {
                    for (var x = column * cell; x < Math.Min(width, (column + 1) * cell); x++)
                    {
                        counts[gray[y * width + x]]++;
                        total++;
                    }
                }

                var (level, seen) = (0, counts[0]);
                while (seen < total * 0.8)
                {
                    seen += counts[++level];
                }

                result[row * columns + column] = (byte)level;
            }
        }

        return result;
    }

    // Lấy ô sáng nhất quanh đó, để ô nằm trọn trong nét chữ to không bị coi là giấy tối.
    private static byte[] Widest(byte[] light, int columns, int rows)
    {
        var result = new byte[light.Length];
        for (var i = 0; i < light.Length; i++)
        {
            var (row, column) = (i / columns, i % columns);
            for (var r = Math.Max(0, row - 2); r <= Math.Min(rows - 1, row + 2); r++)
            {
                for (var c = Math.Max(0, column - 2); c <= Math.Min(columns - 1, column + 2); c++)
                {
                    result[i] = Math.Max(result[i], light[r * columns + c]);
                }
            }
        }

        return result;
    }

    private static (int Index, float Share) Between(int at, int cell, int count)
    {
        var place = Math.Clamp((at + 0.5f) / cell - 0.5f, 0, count - 1);
        return ((int)place, place - (int)place);
    }
}
