using PdfTricc.Application.Common.Interfaces;
using PdfTricc.Application.Common.Models;

namespace PdfTricc.Features.Editor.Pages;

/// <summary>
/// Đo lại chữ cũ ngay trên ảnh scan trước khi che. Chiều cao dòng do máy nhận dạng báo hay dính cả đường kẻ bảng
/// hoặc dòng kế bên, tin theo thì chữ mới to quá và che mất thứ xung quanh.
/// </summary>
public sealed partial class EditorPageViewModel
{
    private const double InkDpi = 300;
    private const double SideGap = 0.07; 

    /// <summary>Khung, cỡ và chân chữ theo đúng nét mực; <see cref="Spot.Ink"/> nằm gọn giữa các đường kẻ. Hình quá mờ thì chỉ sửa cỡ.</summary>
    private static async Task<Spot> TightenAsync(IPdfDocument document, IPdfDocument sheet, Spot spot)
    {
        var probe = new PdfTextStyle("Arial", 10, false, false, 0);
        var typed = (await MeasureAsync(sheet, 0, spot.Seen, probe) + await MeasureAsync(sheet, 0, spot.Seen, probe with { Family = "Times New Roman" })) / 20;
        if (typed <= 0)
        {
            return spot;
        }

        var size = Math.Clamp(spot.Box.Width / typed, spot.Size * 0.3, spot.Size * 1.5);
        var (baseline, page) = (spot.Baseline, document.Pages[spot.Page]);
        var picture = await document.CaptureAsync(spot.Page, new PdfRect(spot.Box.X - size, baseline - 2 * size, Math.Max(spot.Tail is { } reach ? reach.Limit - spot.Box.X : spot.Room, spot.Box.Width) + 2 * size, 3.2 * size).FitInside(page), InkDpi);
        var ink = new InkMap(picture, spot.Box.X, spot.Box.Right);
        if (!ink.IsClear)
        {
            return spot with { Tail = null, Room = spot.Tail is null ? spot.Room : spot.Box.Width, Box = new PdfRect(spot.Box.X, baseline - size * 0.95, spot.Box.Width, size * LineShare) };
        }

        var em = size * ink.Scale;
        var (left, right, foot) = (ink.Column(spot.Box.X), ink.Column(spot.Box.Right), ink.Row(baseline));
        var (ceiling, floor) = ink.Rules(left, right, foot, em);
        foot = ink.Foot(left, right, foot, em, ceiling, floor);
        (left, right) = ink.Sides(left, right, foot, em, ceiling, floor);
        var (top, bottom) = ink.Heights(left, right, foot, Math.Max(em, ink.Body(left, right, foot, em) / 0.72), ceiling, floor); 
        if (right - left < 2 || bottom - top < 2)
        {
            return spot with { Tail = null, Room = spot.Tail is null ? spot.Room : spot.Box.Width, Box = new PdfRect(spot.Box.X, baseline - size * 0.95, spot.Box.Width, size * LineShare) };
        }

        var (from, to) = (ink.X(left), ink.X(right));
        size = (to - from) / Math.Max(0.2, typed - 2 * SideGap);
        baseline = ink.Y(foot);
        var x = from - SideGap * size;
        var room = Math.Min(spot.Room, Math.Max(to, ink.X(ink.Obstacle(right, foot, em)) - 0.25 * size) - x);
        var rest = spot.Tail;
        if (rest is { } tail)
        {
            if (ink.Wall(right, ink.Column(tail.End), foot, em) is { } wall)
            {
                rest = tail = tail with { End = ink.X(wall), Limit = ink.X(wall) }; // vạch bảng chen giữa: chỉ dời trong ô của nó
            }

            // Chữ phía sau dời đi được, nên chỗ trống là khoảng từ cuối dòng tới thứ kế tiếp, chia đều cho các chỗ thay trong dòng.
            var free = Math.Min(tail.Limit, ink.X(ink.Obstacle(ink.Column(tail.End), foot, em)) - 0.5 * size) - tail.End;
            room = to - x + SideGap * size + Math.Max(0, free) / tail.Share;
        }

        const double halo = 0.6; 
        var (y1, y2) = (Math.Max(ink.Y(top) - halo, ink.Y(ceiling)), Math.Min(ink.Y(bottom) + halo, ink.Y(floor)));
        return spot with
        {
            Box = new PdfRect(x, baseline - size * 0.95, to - from + 2 * SideGap * size, size * LineShare),
            Room = room,
            Tail = rest,
            Ink = new PdfRect(from - halo, y1, to - from + 2 * halo, y2 - y1),
            Look = new Look(ink, left, right, top, bottom, foot, Math.Min(ink.Body(left, right, foot, em) / 0.72 / ink.Scale, spot.Size * 1.1)),
        };
    }

    /// <summary>Các điểm mực của một mảnh trang. Hàng, cột tính bằng điểm ảnh của mảnh đó.</summary>
    private sealed class InkMap
    {
        private readonly PdfPicture _picture;
        private readonly bool[] _ink;
        private readonly bool[] _faint; // đường kẻ mảnh có chỗ rất nhạt, lấy ngưỡng thường thì tưởng là đứt
        private readonly bool _onLight = true;

        public InkMap(PdfPicture picture, double from, double to)
        {
            _picture = picture;
            Scale = picture.Width / picture.Bounds.Width;
            var gray = WithoutStamp(picture.Pixels);
            var (left, right) = (Column(from), Column(to));
            var tones = new List<byte>();
            for (var y = 0; y < picture.Height; y++)
            {
                for (var x = left; x < right; x++)
                {
                    tones.Add(gray[y * picture.Width + x]);
                }
            }

            tones.Sort();
            if (tones.Count > 0 && tones[tones.Count / 2] is < 190 and var ground && tones[tones.Count * 49 / 50] - ground > 1.3 * (ground - tones[tones.Count / 50]))
            {
                // Chữ sáng trên nền tối: đảo lại để đo như chữ đen giấy trắng.
                _onLight = false;
                gray = [.. gray.Select(t => (byte)(255 - t))];
                tones = [.. tones.Select(t => (byte)(255 - t)).Reverse()];
            }

            var (dark, paper) = tones.Count == 0 ? (0, 0) : (tones[tones.Count / 50], tones[tones.Count * 3 / 4]);
            IsClear = paper - dark >= 50;
            Dark = [.. gray.Select(t => (float)Math.Clamp((paper - t) / Math.Max(1.0, paper - dark), 0, 1)).Select(t => t < 0.15f ? 0 : t)]; // bỏ hạt nhiễu của giấy
            _ink = [.. gray.Select(t => t < paper - 0.4 * (paper - dark))];
            _faint = [.. gray.Select(t => t < paper - 0.25 * (paper - dark))];
        }

        private static byte[] WithoutStamp(byte[] pixels)
        {
            var gray = Gray(pixels);
            bool IsRed(int i) => pixels[i * 4 + 2] - Math.Max(pixels[i * 4], pixels[i * 4 + 1]) > 25;
            var black = Enumerable.Range(0, gray.Length).Count(i => gray[i] < 110 && !IsRed(i));
            if (black > 0.01 * gray.Length)
            {
                for (var i = 0; i < gray.Length; i++)
                {
                    gray[i] = IsRed(i) ? pixels[i * 4 + 2] : gray[i];
                }
            }

            return gray;
        }

        public bool IsClear { get; }

        public PdfPicture Picture => _picture;

        public int Width => _picture.Width;

        /// <summary>Độ đậm từng điểm ảnh, từ 0 (giấy) tới 1 (mực).</summary>
        public float[] Dark { get; }

        /// <summary>Màu mực 0xRRGGBB: lấy trong lòng nét chữ, vì viền nét đã nhoè sang màu giấy.</summary>
        public int Color(int left, int right, int top, int bottom)
        {
            var (inside, all) = (new List<int>(), new List<int>());
            for (var y = top; y < bottom; y++)
            {
                for (var x = left; x < right; x++)
                {
                    if (At(x, y))
                    {
                        all.Add(y * _picture.Width + x);
                        if (At(x - 1, y) && At(x + 1, y) && At(x, y - 1) && At(x, y + 1))
                        {
                            inside.Add(all[^1]);
                        }
                    }
                }
            }

            if (all.Count == 0)
            {
                return 0;
            }

            var darkest = Mean([.. all.OrderByDescending(i => Dark[i]).Take(Math.Max(1, all.Count / 30))]);
            var usual = inside.Count > 0.5 * all.Count ? Mean(inside) : darkest;
            var (r, g, b) = Tint(darkest) < 30 ? Tint(usual) < 30 ? usual : darkest : usual; 
            if (inside.Count <= 0.5 * all.Count && _onLight)
            {
                // Nét mảnh thì máy scan làm nhạt đi, mực thật đậm hơn; chữ màu thì giữ nguyên kênh sáng nhất.
                var most = Tint((r, g, b)) < 30 ? -1 : Math.Max(r, Math.Max(g, b));
                (r, g, b) = (Deeper(r, most), Deeper(g, most), Deeper(b, most));
            }

            if (Tint((r, g, b)) < 30)
            {
                r = g = b = (r + g + b) / 3; 
            }

            return r << 16 | g << 8 | b;

            (int R, int G, int B) Mean(List<int> at) => (Channel(at, 2), Channel(at, 1), Channel(at, 0));
            int Channel(List<int> at, int channel) => (int)Math.Round(at.Average(i => (double)_picture.Pixels[i * 4 + channel]));
            static int Deeper(int level, int most) => level == most ? level : level * 3 / 4;
            static int Tint((int R, int G, int B) c) => Math.Max(c.R, Math.Max(c.G, c.B)) - Math.Min(c.R, Math.Min(c.G, c.B));
        }

        public double Scale { get; }

        public int Column(double x) => Math.Clamp((int)Math.Round((x - _picture.Bounds.X) * Scale), 0, _picture.Width);

        public int Row(double y) => Math.Clamp((int)Math.Round((y - _picture.Bounds.Y) * Scale), 0, _picture.Height);

        public double X(int column) => _picture.Bounds.X + column / Scale;

        public double Y(int row) => _picture.Bounds.Y + row / Scale;

        private bool At(int x, int y) => x >= 0 && y >= 0 && x < _picture.Width && y < _picture.Height && _ink[y * _picture.Width + x];

        private bool Lined(int x, int y) => x >= 0 && y >= 0 && x < _picture.Width && y < _picture.Height && _faint[y * _picture.Width + x];

        private int InRow(int y, int left, int right) => Enumerable.Range(left, Math.Max(0, right - left)).Count(x => At(x, y));

        private int InColumn(int x, int top, int bottom) => Enumerable.Range(top, Math.Max(0, bottom - top)).Count(y => At(x, y));

        /// <summary>Tìm đường kẻ ngang chạy suốt phía trên, phía dưới chữ (cho hơi nghiêng), bỏ nó khỏi mực và trả khoảng nằm giữa hai đường.</summary>
        public (int Ceiling, int Floor) Rules(int left, int right, int foot, double em)
        {
            var (ceiling, floor, thick) = (0, _picture.Height, (int)Math.Ceiling(0.2 * em));
            var rules = new List<(int[] Tops, int[] Bottoms)>();
            for (var start = 0; start < _picture.Height; start++)
            {
                // Khung hay thò ra ngoài ô bảng một chút, nên dò từ cả hai đầu lẫn giữa. Chân chữ máy báo có khi nằm dưới cả
                // đường kẻ, nên chỉ chữ quá ngắn (nét ngang của nó dễ lẫn với đường kẻ) mới bỏ qua phần thân chữ.
                var path = right - left < 2 * em && start > foot - 0.6 * em && start < foot ? null
                    : new[] { left, left + (right - left) / 10, (left + right) / 2, right - 1 }.Where(x => Lined(x, start)).Select(x => Trace(left, right, x, start)).FirstOrDefault(p => p is not null);
                if (path is null)
                {
                    continue;
                }

                var (tops, bottoms) = (new int[path.Length], new int[path.Length]);
                for (var i = 0; i < path.Length; i++)
                {
                    (tops[i], bottoms[i]) = (path[i], path[i] + 1);
                    while (path[i] - tops[i] < thick && At(left + i, tops[i] - 1))
                    {
                        tops[i]--;
                    }

                    while (bottoms[i] - path[i] < thick && At(left + i, bottoms[i]))
                    {
                        bottoms[i]++;
                    }
                }

                rules.Add((tops, bottoms));
            }

            foreach (var (tops, bottoms) in rules)
            {
                var (upper, lower) = (tops.Order().ElementAt(tops.Length / 10), bottoms.Order().ElementAt(bottoms.Length * 9 / 10));
                if ((upper + lower) / 2 < foot - 0.5 * em)
                {
                    ceiling = Math.Max(ceiling, lower + 1);
                }
                else
                {
                    floor = Math.Min(floor, upper - 1);
                }
            }

            return (ceiling, Math.Max(floor, ceiling));
        }

        private int[]? Trace(int left, int right, int seed, int start)
        {
            var (path, gaps, edge) = (new int[Math.Max(0, right - left)], 0, 0.1 * (right - left));
            foreach (var step in new[] { 1, -1 })
            {
                var (y, gap) = (start, 0);
                for (var x = seed; x >= left && x < right; x += step)
                {
                    var next = Lined(x, y) ? y : Lined(x, y - 1) ? y - 1 : Lined(x, y + 1) ? y + 1 : -1;
                    (y, gap, gaps) = next < 0 ? (y, gap + 1, gaps + 1) : (next, 0, gaps);
                    if (gap > 2 && (step > 0 ? right - x : x - left) < edge)
                    {
                        // Đường kẻ dừng ở mép ô, phần khung còn lại nằm ngoài bảng.
                        for (gaps -= gap; x >= left && x < right; x += step)
                        {
                            path[x - left] = y;
                        }

                        break;
                    }

                    if (gap > 2 || gaps > 2 + 0.03 * path.Length || Math.Abs(y - start) > 2 + 0.03 * path.Length)
                    {
                        return null;
                    }

                    path[x - left] = y;
                }
            }

            return path.Length > 0 ? path : null;
        }

        /// <summary>Chân chữ: chỗ lượng mực giảm mạnh nhất quanh chỗ máy báo.</summary>
        public int Foot(int left, int right, int foot, double em, int ceiling, int floor, double reach = 0.3)
        {
            var (best, most) = (foot, 0);
            for (var y = Math.Max(ceiling + 3, (int)(foot - reach * em)); y <= Math.Min(floor, foot + reach * em); y++)
            {
                var drop = Enumerable.Range(1, 3).Sum(i => InRow(y - i, left, right) - (y + i - 1 < floor ? InRow(y + i - 1, left, right) : 0));
                if (drop > most)
                {
                    (best, most) = (y, drop);
                }
            }

            return best;
        }

        /// <summary>Hai mép nét chữ; vạch dọc của bảng dính vào khung thì bỏ ra.</summary>
        public (int Left, int Right) Sides(int left, int right, int foot, double em, int ceiling, int floor)
        {
            var (top, bottom) = (Math.Max(ceiling, (int)(foot - 1.1 * em)), Math.Min(floor, (int)(foot + 0.3 * em)));
            bool Wall(int x) => At(x, (top + bottom) / 2) && Enumerable.Range(top, Math.Max(0, bottom - top)).Count(y => At(x - 1, y) || At(x, y) || At(x + 1, y)) >= 0.92 * (bottom - top); // vạch hơi nghiêng vẫn tính
            bool Blank(int x) => InColumn(x, top, bottom) < 1;
            var reach = (int)(0.4 * em);
            var (first, last) = (left, right - 1);
            for (var x = left; x < Math.Min(right, left + reach); x++)
            {
                first = Wall(x) ? x + 1 : first;
            }

            for (var x = right - 1; x > Math.Max(left, right - reach); x--)
            {
                last = Wall(x) ? x - 1 : last;
            }

            for (var i = 0; i < 0.15 * em && !Blank(first) && !Blank(first - 1) && !Wall(first - 1); i++)
            {
                first--;
            }

            for (var i = 0; i < 0.15 * em && !Blank(last) && !Blank(last + 1) && !Wall(last + 1); i++)
            {
                last++;
            }

            while (first < last && Blank(first))
            {
                first++;
            }

            while (last > first && Blank(last))
            {
                last--;
            }

            return (first, last + 1);
        }

        /// <summary>Chiều cao thân chữ, không tính dấu.</summary>
        public int Body(int left, int right, int foot, double em)
        {
            var low = (int)Math.Max(1, 0.4 * em);
            var usual = Enumerable.Range(foot - low, low).Average(y => InRow(y, left, right));
            var height = low;
            while (height < 1.6 * em && InRow(foot - height - 1, left, right) >= 0.3 * usual)
            {
                height++;
            }

            return height;
        }

        /// <summary>Từ dấu cao nhất tới nét thấp nhất của chữ, không lấn sang dòng bên.</summary>
        public (int Top, int Bottom) Heights(int left, int right, int foot, double em, int ceiling, int floor)
        {
            var (top, bottom) = ((int)(foot - 0.5 * em), foot);
            for (var (y, blank) = (top, 0); y >= Math.Max(ceiling, foot - 1.15 * em) && blank <= 0.14 * em; y--)
            {
                (top, blank) = InRow(y, left, right) > 1 ? (y, 0) : (top, blank + 1);
            }

            for (var (y, blank) = (foot, 0); y < Math.Min(floor, foot + 0.32 * em) && blank <= 0.16 * em; y++)
            {
                (bottom, blank) = InRow(y, left, right) > 1 ? (y + 1, 0) : (bottom, blank + 1);
            }

            return (Math.Max(top, ceiling), Math.Min(bottom, floor));
        }

        /// <summary>Vạch đứng đầu tiên trong khoảng này, cao hơn hẳn nét chữ; trả về chỗ ngay trước nó.</summary>
        public int? Wall(int left, int right, int foot, double em)
        {
            var (top, bottom) = (Math.Max(0, (int)(foot - 1.2 * em)), Math.Min(_picture.Height, (int)(foot + 0.4 * em)));
            for (var x = left; x < right; x++)
            {
                if (InColumn(x, top, bottom) >= 0.95 * (bottom - top))
                {
                    return Math.Max(left, x - 2);
                }
            }

            return null;
        }

        /// <summary>Chỗ dòng chữ hết hẳn: khung máy đọc hay hụt mất nửa chữ cuối. Vạch bảng đứng sát thì không lấy.</summary>
        public int End(int near, int foot, double em)
        {
            var (top, bottom, last, blank) = ((int)(foot - 1.1 * em), (int)(foot + 0.3 * em), near, 0);
            for (var x = near; x < Math.Min(_picture.Width, near + 0.8 * em) && blank <= 0.15 * em; x++)
            {
                var dark = InColumn(x, top, bottom);
                if (dark >= 0.9 * (bottom - top))
                {
                    return Math.Max(near, Math.Min(last, x - 1));
                }

                (last, blank) = dark > 0 ? (x + 2, 0) : (last, blank + 1);
            }

            return Math.Min(last, _picture.Width);
        }

        /// <summary>Cột đầu tiên bên phải có thứ khác: vạch bảng, chữ ký, chữ kế bên.</summary>
        public int Obstacle(int right, int foot, double em)
        {
            var (top, need) = ((int)(foot - 0.7 * em), Math.Max(3, 0.12 * em));
            for (var x = right + (int)(0.2 * em); x < _picture.Width; x++)
            {
                if (InColumn(x, top, foot) >= need)
                {
                    return x;
                }
            }

            return _picture.Width;
        }
    }
}
