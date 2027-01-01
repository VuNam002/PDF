using System.Text.Json;
using PdfTricc.Application.Common.Interfaces;
using PdfTricc.Application.Common.Models;

namespace PdfTricc.Features.Editor.Pages;
public sealed partial class EditorPageViewModel
{
    private const double TypedEm = 48; 

    /// <summary>Phông để so. Hai phông đầu gặp nhiều nhất, các phông sau phải giống hơn hẳn mới được chọn.</summary>
    private static readonly (string Family, double Handicap)[] Known = [("Arial", 0), ("Times New Roman", 0), ("Arial Narrow", 0.01), ("Calibri", 0.05), ("Tahoma", 0.05), ("Courier New", 0.2)];

    private const int Finalists = 6;

    private const double Sure = 0.35; 

    /// <summary>Nét chữ cũ trên hình, tính bằng điểm ảnh.</summary>
    /// <param name="Size">Cỡ chữ (điểm) đoán theo chiều cao thân chữ.</param>
    private sealed record Look(InkMap Map, int Left, int Right, int Top, int Bottom, int Foot, double Size);

    private readonly record struct Face(string Family, bool Bold, bool Italic);

    /// <summary>Chữ cũ gõ thử bằng một kiểu.</summary>
    /// <param name="Sums">Tổng độ đậm dồn từ góc trên trái, để lấy trung bình một ô thật nhanh.</param>
    /// <param name="Before">Khoảng từ chỗ đặt chữ tới nét đầu tiên, tính theo cỡ chữ.</param>
    private sealed record Typed(double[] Sums, int Width, int Height, int Left, int Right, int Foot, double Before);

    private readonly record struct Fit(double Score, double Size, double Stretch, double Baseline, double X);

    /// <summary>Che chữ trong ảnh scan rồi gõ chữ mới đúng kiểu, đúng chỗ. Cùng một chữ ở nhiều trang thì dùng chung một kiểu.</summary>
    /// <returns>Theo thứ tự của <paramref name="spots"/>; null là không chắc chữ cũ nằm tới đâu nên không che.</returns>
    private async Task<IReadOnlyList<PdfCover?>> PlanCoversAsync(IPdfDocument document, IReadOnlyList<Spot> spots, string by, JsonElement a, Action<double>? progress, CancellationToken cancel) =>
        [.. (await LayCoversAsync(document, spots, by, a, progress, cancel, [])).Select(l => l?.Cover)];

    /// <param name="Spot">Chỗ đã đo lại theo nét mực.</param>
    /// <param name="Shift">Chữ đứng ngay sau phải dời sang phải bấy nhiêu để nối tiếp chữ mới.</param>
    private sealed record Laid(Spot Spot, PdfCover Cover, double Shift)
    {
        /// <summary>Chữ mới có nhiều kiểu thì mỗi kiểu một cụm; null là lấy theo <see cref="Cover"/>.</summary>
        public IReadOnlyList<PdfPatchText>? Texts { get; init; }
    }

    /// <summary>Như <see cref="PlanCoversAsync"/>, kèm số đo để dời phần còn lại của dòng.</summary>
    /// <param name="typed">Các chữ đã gõ thử, để dùng lại cho lần sau.</param>
    private async Task<IReadOnlyList<Laid?>> LayCoversAsync(IPdfDocument document, IReadOnlyList<Spot> spots, string by, JsonElement a, Action<double>? progress, CancellationToken cancel, Dictionary<(string, Face), Typed?> typed)
    {
        await using var sheet = await engine.CreateAsync("nhap.pdf"); // gõ thử trên giấy trắng: gõ trên trang scan thì lần nào cũng phải vẽ lại cả tấm ảnh
        var (fits, tight) = (new List<Dictionary<Face, Fit>>(), new List<Spot>());
        var faces = Known.Select(k => k.Family).Append(_newTextStyle.Family).Distinct().Where(f => engine.FontFamilies.Contains(f));
        faces = Str(a, "font").Length > 0 ? [StyleOf(a, 12).Family] : faces;
        var choices = (from family in faces from bold in new[] { false, true } from italic in new[] { false, true }
                       where (Flag(a, "bold") ?? bold) == bold && (Flag(a, "italic") ?? italic) == italic select new Face(family, bold, italic)).ToList();
        foreach (var given in spots)
        {
            cancel.ThrowIfCancellationRequested();
            var bare = WithoutBorders(given);
            var spot = await TightenAsync(document, sheet, bare with { Seen = Corrected(bare, bare.Old ?? Str(a, "find").Trim()) });
            tight.Add(spot);
            var found = new Dictionary<Face, Fit>();
            if (spot.Look is { } look)
            {
                foreach (var face in choices)
                {
                    if (!typed.TryGetValue((spot.Seen, face), out var sample))
                    {
                        typed[(spot.Seen, face)] = sample = await TypeAsync(sheet, spot, face);
                    }
                }

                var samples = choices.Select(face => (Face: face, Typed: typed[(spot.Seen, face)])).Where(s => s.Typed is not null).ToList();
                // So nhanh để loại các kiểu không giống, rồi mới so kỹ vài kiểu còn lại.
                if (samples.Count > Finalists)
                {
                    samples = await Task.Run(() => samples.AsParallel().Select(s => (Sample: s, Score: Handicapped(s.Face, Compare(look, s.Typed!, isRough: true).Score))).ToList().OrderByDescending(s => s.Score).Take(Finalists).Select(s => s.Sample).ToList(), cancel);
                }

                foreach (var (face, fit) in await Task.Run(() => samples.AsParallel().Select(s => (s.Face, Compare(look, s.Typed!))).ToList(), cancel))
                {
                    if (face.Family == "Courier New" && fit.Stretch is < 0.85 or > 1.15 && choices.Exists(c => c.Family != face.Family))
                    {
                        continue; 
                    }

                    found[face] = fit with { Score = Handicapped(face, fit.Score) };
                }
            }

            fits.Add(found);
            progress?.Invoke((double)tight.Count / spots.Count);
        }

        var covers = new List<Laid?>();
        for (var i = 0; i < tight.Count; i++)
        {
            Face? face = null;
            var alike = new List<int>();
            if (fits[i].Count > 0)
            {
                double Height(int at) => fits[at].Values.MaxBy(f => f.Score).Size;

                bool Suits(int at, int other) => fits[at].TryGetValue(fits[other].MaxBy(f => f.Value.Score).Key, out var its) && its.Score > fits[at].Values.Max(f => f.Score) - 0.08;
                bool IsMate(int at) => tight[at].Group is { } group && group == tight[i].Group; 
                alike = Enumerable.Range(0, tight.Count).Where(k => fits[k].Count > 0 && (k == i || Suits(k, i) || IsMate(k)) && (tight[k].Seen == tight[i].Seen || IsMate(k)) && Math.Abs(Height(k) / Height(i) - 1) < 0.15).ToList();
                face = fits[i].Keys.MaxBy(f => alike.Sum(k => fits[k].TryGetValue(f, out var fit) ? fit.Score : 0));
            }

            var fit = face is { } key ? fits[i][key] : default;
            if (face is { } shared && alike.Count > 2)
            {
                var usual = alike.Where(k => fits[k].ContainsKey(shared)).Select(k => fits[k][shared].Stretch).Order().ToList();
                fit = usual[usual.Count / 2] is var stretch && Math.Abs(fit.Stretch / stretch - 1) < 0.1 ? fit with { Size = fit.Size * fit.Stretch / stretch, Stretch = stretch } : fit;
            }

            if (face is { } sure && fit.Score < Sure && tight[i] is { Look: { } look } spot && await MeasureAsync(sheet, 0, spot.Seen, new PdfTextStyle(sure.Family, look.Size, sure.Bold, sure.Italic, 0)) is > 0 and var natural)
            {
                fit = new Fit(fit.Score, look.Size, Math.Clamp(spot.Box.Width / natural, 0.65, 1.1), spot.Baseline, spot.Box.X);
                if (spot.Box.Width > 1.5 * natural)
                {
                    covers.Add(null); 
                    continue;
                }
            }

            covers.Add(await PlanCoverAsync(document, sheet, tight[i], by, a, face, fit));
        }

        return covers;
    }

    private static double Handicapped(Face face, double score) => score - Known.FirstOrDefault(k => k.Family == face.Family, (face.Family, 0.03)).Item2 - (face.Italic ? 0.02 : 0) - (face.Bold ? 0.03 : 0);

    /// <summary>Vạch bảng sát chữ hay bị đọc thành "I", "[", "|" dính vào đầu hoặc cuối: bỏ đi, không thì gõ cả vạch đó ra trang.</summary>
    private static Spot WithoutBorders(Spot spot)
    {
        const string strokes = "I[]|l!";
        var end = Math.Min(spot.Seen.Length, spot.At + spot.Length);
        if (spot.At == 0 || !spot.Seen[..spot.At].All(strokes.Contains))
        {
            return end < spot.Seen.Length && spot.Seen[end..].All("[]|".Contains) ? spot with { Seen = spot.Seen[..end] } : spot;
        }

        return spot with { Seen = spot.Seen[spot.At..], At = 0 };
    }

    /// <summary>Chữ thật sự có trên trang: máy đọc sai vài nét ("QLDR") thì lấy theo chữ đang tìm ("QLDA"), hoa thường theo trang.</summary>
    private static string Corrected(Spot spot, string find)
    {
        var end = Math.Min(spot.Seen.Length, spot.At + spot.Length);
        var old = spot.Seen[spot.At..end];
        if (PdfFind.Plain(find) == find && PdfFind.Plain(old) != old)
        {
            return spot.Seen; 
        }

        var upper = old.Count(char.IsUpper) > old.Count(char.IsLower);
        var right = find.Length != old.Length ? (upper ? find.ToUpper(Vietnamese) : find) : string.Concat(find.Zip(old, (f, o) => char.IsUpper(o) || !char.IsLetter(o) && upper ? char.ToUpper(f, Vietnamese) : char.ToLower(f, Vietnamese)));
        return spot.Seen[..spot.At] + right + spot.Seen[end..];
    }

    private async Task<Laid> PlanCoverAsync(IPdfDocument document, IPdfDocument sheet, Spot spot, string by, JsonElement a, Face? face, Fit fit)
    {
        var end = Math.Min(spot.Seen.Length, spot.At + spot.Length);
        var text = spot.Seen[..spot.At] + SameCase(spot.Seen[spot.At..end], spot.Old ?? Str(a, "find").Trim(), spot.New ?? by) + spot.Seen[end..];
        var (style, x, baseline) = (StyleOf(a, spot.Size), spot.Box.X, spot.Baseline);
        if (face is { } known && spot.Look is { } look)
        {
            style = style with { Family = known.Family, Bold = known.Bold, Italic = known.Italic, Color = ColorOf(a) ?? look.Map.Color(look.Left, look.Right, look.Top, look.Bottom) };
            style = Num(a, "size") is null ? style with { Size = fit.Size, Stretch = fit.Stretch } : style;
            (x, baseline) = (fit.X, fit.Baseline);
        }

        var (area, centered, room, after) = (spot.Area, spot.Centered, spot.Room, spot.Box.Right - (spot.Tail is null ? 0 : (SideGap - 0.01) * spot.Size)); // chữ gõ ra gần như không chừa mép, tính dư thì chữ sau dính vào
        if (spot.Seen[..spot.At].Any(char.IsLetterOrDigit) || spot.Seen[end..].Any(char.IsLetterOrDigit))
        {
            var before = spot.At == 0 ? 0 : await MeasureAsync(sheet, 0, spot.Seen[..spot.At], style);
            var old = await MeasureAsync(sheet, 0, spot.Seen[spot.At..end], style);
            text = text[spot.At..^(spot.Seen.Length - end)];
            var left = spot.At == 0 ? area.X : x + before;
            var right = end == spot.Seen.Length ? area.Right : Math.Min(area.Right, x + before + old);
            (x, centered) = (x + before, false);
            after = end == spot.Seen.Length ? after : right;
            room = end == spot.Seen.Length || spot.Tail is not null ? spot.Box.X + spot.Room - spot.Box.Right + after - x : right - x;
            area = new PdfRect(left, area.Y, Math.Max(1, right - left), area.Height);
        }

        var width = await MeasureAsync(sheet, 0, text, style);
        centered = Str(a, "align") is { Length: > 0 } align ? align == "center" : centered;
        room = centered ? 2 * Math.Min(spot.Box.X + spot.Box.Width / 2 - 14, spot.Room - spot.Box.Width / 2) : room;
        if (width > room && room > 0)
        {
            var squeeze = Math.Max(0.8, room / width);
            var shrink = Math.Max(0.5, room / width / squeeze);
            (style, width) = (style with { Stretch = style.Stretch * squeeze, Size = style.Size * shrink }, width * squeeze * shrink);
        }

        style = style with { Size = Math.Round(style.Size, 1) };
        x = centered && width > 0 ? spot.Box.X + (spot.Box.Width - width) / 2 : x;
        var gap = text.Length == 0 ? 0.25 * style.Size : 0; // xoá hẳn chữ thì bỏ luôn một dấu cách
        return new Laid(spot, new PdfCover(spot.Page, area.FitInside(document.Pages[spot.Page]), x, baseline, text, style), x + width - after - gap);
    }

    /// <summary>Gõ thử chữ cũ bằng một kiểu, chỉ để xem, file không đổi. null là phông không gõ được chữ này.</summary>
    private static async Task<Typed?> TypeAsync(IPdfDocument sheet, Spot spot, Face face)
    {
        var page = sheet.Pages[0];
        var size = Math.Min(24, (page.Width - 60) / (0.9 * spot.Seen.Length + 1));
        var (x, baseline, scale) = (30.0, page.Height / 2, TypedEm / size);
        var area = new PdfRect(10, baseline - 1.5 * size, page.Width - 20, 2.1 * size);
        var place = new PdfTextPlace([], x, baseline, new PdfTextStyle(face.Family, size, face.Bold, face.Italic, 0), area);
        if (await sheet.PreviewTextAsync(0, place, spot.Seen, [], (int)(page.Width * scale)) is not { Carets: { Count: > 1 } carets } drawn || carets[^1].Line != carets[0].Line)
        {
            return null;
        }

        return await Task.Run(() =>
        {
            var gray = Gray(drawn.Pixels);
            var (wide, tall, foot) = (drawn.PixelWidth, drawn.PixelHeight, (int)Math.Round((baseline / page.Height - drawn.Top) / drawn.Height * drawn.PixelHeight));
            var (from, to) = (Math.Max(0, (int)(foot - 1.4 * TypedEm)), Math.Min(tall, (int)(foot + 0.5 * TypedEm)));
            var paper = gray.Skip(from * wide).Take((to - from) * wide).Order().ElementAt((to - from) * wide * 3 / 4);
            var sums = new double[(wide + 1) * (tall + 1)];
            var (left, right) = (wide, 0);
            for (var y = 0; y < tall; y++)
            {
                var row = 0.0;
                for (var column = 0; column < wide; column++)
                {
                    var dark = y < from || y >= to ? 0 : Math.Clamp((paper - gray[y * wide + column]) / Math.Max(1.0, paper), 0, 1);
                    row += dark = dark < 0.15 ? 0 : dark;
                    sums[(y + 1) * (wide + 1) + column + 1] = sums[y * (wide + 1) + column + 1] + row;
                    (left, right) = dark > 0.5 ? (Math.Min(left, column), Math.Max(right, column + 1)) : (left, right);
                }
            }

            return right > left ? new Typed(sums, wide, tall, left, right, foot, (left - x / page.Width * wide) / TypedEm) : null;
        });
    }

    /// <summary>Tìm cỡ chữ và chân chữ để chữ gõ thử trùng khít hình nhất, hai mép ngang luôn khớp.</summary>
    /// <param name="isRough">Chỉ thử vài độ co giãn, đủ để biết kiểu nào không giống.</param>
    private static Fit Compare(Look look, Typed typed, bool isRough = false)
    {
        var (map, columns) = (look.Map, look.Right - look.Left);
        var margin = Math.Max(2, (look.Bottom - look.Top) / 5);
        var (top, rows) = (look.Top - margin, look.Bottom - look.Top + 2 * margin);
        var (seen, sharp) = (new double[rows * columns], new double[rows * columns]);
        for (var y = margin; y < rows - margin; y++)
        {
            for (var x = 0; x < columns; x++)
            {
                seen[y * columns + x] = map.Dark[(top + y) * map.Width + look.Left + x];
            }
        }

        var across = (double)(typed.Right - typed.Left) / columns;
        var strong = Strongest(seen);
        var ink = seen.Sum() / strong;
        seen = [.. seen.Select(p => p / strong)];
        var best = new Fit(double.MinValue, 0, 1, 0, 0);
        void Try(double stretch, double shift)
        {
            var down = across * stretch; 
            for (var y = 0; y < rows; y++)
            {
                var from = typed.Foot + (top + y - look.Foot - shift) * down;
                for (var x = 0; x < columns; x++)
                {
                    sharp[y * columns + x] = Mean(typed.Left + x * across, from, typed.Left + (x + 1) * across, from + down);
                }
            }

            Score(sharp, stretch, shift, down);
            if (!isRough)
            {
                Score(Blurred(sharp), stretch, shift, down);
            }
        }

        void Score(double[] drawn, double stretch, double shift, double down)
        {
            double b = 0, bb = 0, ab = 0, aa = 0;
            var full = Strongest(drawn);
            for (var i = 0; i < seen.Length; i++)
            {
                var (p, q) = (seen[i], drawn[i] / full);
                (aa, b, bb, ab) = (aa + p * p, b + q, bb + q * q, ab + p * q);
            }

            double n = rows * columns;
            var spread = Math.Sqrt((aa - ink * ink / n) * (bb - b * b / n));
            if (spread <= 0 || b <= 0)
            {
                return;
            }

            var score = (ab - ink * b / n) / spread - 0.35 * Math.Abs(Math.Log(ink / b));
            if (score > best.Score)
            {
                var size = TypedEm / down / map.Scale;
                best = new Fit(score, size, stretch, map.Y(look.Foot) + shift / map.Scale, map.X(look.Left) - typed.Before * size * stretch);
            }
        }

        for (var stretch = 0.5; stretch < 1.45; stretch *= isRough ? 1.1 : 1.04)
        {
            Try(stretch, 0);
        }

        if (isRough)
        {
            return best;
        }

        var near = best.Stretch;
        for (var step = -3; step <= 3; step++)
        {
            for (var shift = -2; shift <= 2; shift++)
            {
                Try(near * (1 + 0.013 * step), shift);
            }
        }

        return Math.Abs(best.Stretch - 1) < 0.04 ? best with { Size = best.Size * best.Stretch, Stretch = 1 } : best;

        double[] Blurred(double[] from)
        {
            var result = new double[from.Length];
            for (var y = 1; y < rows - 1; y++)
            {
                for (var x = 1; x < columns - 1; x++)
                {
                    var i = y * columns + x;
                    result[i] = (from[i - columns - 1] + from[i - columns] + from[i - columns + 1] + from[i - 1] + 2 * from[i] + from[i + 1] + from[i + columns - 1] + from[i + columns] + from[i + columns + 1]) / 10;
                }
            }

            return result;
        }

        static double Strongest(double[] dark) => Math.Max(0.05, dark.Where(d => d > 0).OrderDescending().ElementAtOrDefault(dark.Count(d => d > 0) / 20));

        double Mean(double x1, double y1, double x2, double y2)
        {
            var (l, r) = (Math.Clamp((int)Math.Round(x1), 0, typed.Width), Math.Clamp((int)Math.Round(x2), 0, typed.Width));
            var (t, u) = (Math.Clamp((int)Math.Round(y1), 0, typed.Height), Math.Clamp((int)Math.Round(y2), 0, typed.Height));
            (r, u) = (Math.Max(r, Math.Min(typed.Width, l + 1)), Math.Max(u, Math.Min(typed.Height, t + 1)));
            var wide = typed.Width + 1;
            return r <= l || u <= t ? 0 : (typed.Sums[u * wide + r] - typed.Sums[t * wide + r] - typed.Sums[u * wide + l] + typed.Sums[t * wide + l]) / ((r - l) * (u - t));
        }
    }

    private static byte[] Gray(byte[] pixels) => [.. Enumerable.Range(0, pixels.Length / 4).Select(i => pixels[i * 4 + 3] == 0 ? (byte)255 : (byte)((pixels[i * 4] + pixels[i * 4 + 1] * 2 + pixels[i * 4 + 2]) / 4))];
}
