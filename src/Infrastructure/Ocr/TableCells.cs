namespace PdfTricc.Infrastructure.Ocr;

/// <summary>
/// Tìm các ô có đường kẻ bao quanh (bảng, khung tên bản vẽ). Đọc cả trang một lượt thì Tesseract nối chữ của các ô cạnh nhau
/// thành một dòng và đọc sai nhiều; đọc riêng từng ô thì đúng.
/// </summary>
internal static class TableCells
{
    /// <summary>Các ô đủ rộng để chứa một dòng chữ dài, tính bằng điểm ảnh, không gồm đường kẻ.</summary>
    public static List<(int Left, int Top, int Width, int Height)> Find(byte[] gray, int width, int height, double dpi)
    {
        const byte ink = 165;
        var rule = new bool[gray.Length];
        Runs(height, width, (int)(0.45 * dpi), (row, at) => row * width + at);
        Runs(width, height, (int)(0.18 * dpi), (column, at) => at * width + column);

        // Đường kẻ hơi nghiêng thì đứt thành từng bậc: làm dày lên một điểm cho liền.
        var wall = new bool[gray.Length];
        for (var y = 1; y < height - 1; y++)
        {
            for (var x = 1; x < width - 1; x++)
            {
                if (rule[y * width + x])
                {
                    for (var i = -1; i <= 1; i++)
                    {
                        wall[(y + i) * width + x - 1] = wall[(y + i) * width + x] = wall[(y + i) * width + x + 1] = true;
                    }
                }
            }
        }

        var cells = new List<(int, int, int, int)>();
        var waiting = new Stack<int>();
        for (var start = 0; start < wall.Length; start++)
        {
            if (wall[start])
            {
                continue;
            }

            var (left, top, right, bottom, area) = (width, height, 0, 0, 0);
            wall[start] = true;
            waiting.Push(start);
            while (waiting.TryPop(out var at))
            {
                var (x, y) = (at % width, at / width);
                (left, top, right, bottom, area) = (Math.Min(left, x), Math.Min(top, y), Math.Max(right, x), Math.Max(bottom, y), area + 1);
                Visit(x > 0, at - 1);
                Visit(x < width - 1, at + 1);
                Visit(y > 0, at - width);
                Visit(y < height - 1, at + width);
            }

            var (w, h) = (right - left + 1, bottom - top + 1);
            var least = h < 0.5 * dpi ? 1.3 : 0.65; // ô thấp mà hẹp là ô số trong bảng, đọc riêng chỉ tốn thời gian
            if (w >= least * dpi && w <= 0.6 * width && h >= 0.22 * dpi && h <= 2.2 * dpi && area >= 0.75 * w * h)
            {
                cells.Add((left, top, w, h));
            }
        }

        return cells;

        void Visit(bool inside, int at)
        {
            if (inside && !wall[at])
            {
                wall[at] = true;
                waiting.Push(at);
            }
        }

        void Runs(int lines, int length, int least, Func<int, int, int> place)
        {
            // Đường kẻ nghiêng thì sang hàng kế: xem cả hàng trên, hàng dưới.
            bool IsInk(int line, int at) => gray[place(line, at)] < ink || line > 0 && gray[place(line - 1, at)] < ink || line < lines - 1 && gray[place(line + 1, at)] < ink;

            for (var line = 0; line < lines; line++)
            {
                for (var (at, begin) = (0, 0); at <= length; at++)
                {
                    if (at < length && IsInk(line, at))
                    {
                        continue;
                    }

                    for (var i = begin; at - begin >= least && i < at; i++)
                    {
                        rule[place(line, i)] = true;
                    }

                    begin = at + 1;
                }
            }
        }
    }
}
