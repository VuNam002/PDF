using PdfTricc.Application.Common.Models;

namespace PdfTricc.Features.Editor.Pages;

/// <summary>Dời phần còn lại của một dòng chữ trong ảnh scan cho vừa với chữ mới. Dời nguyên hình nên nét chữ không đổi, chỗ máy đọc sai cũng không hiện ra.</summary>
public sealed partial class EditorPageViewModel
{
    /// <param name="parts">Các chỗ thay trong cùng một dòng, từ trái sang phải.</param>
    private static PdfCover MoveLine(IReadOnlyList<Laid> parts)
    {
        var (spot, look) = (parts[0].Spot, parts[0].Spot.Look!);
        var (ink, picture) = (look.Map, look.Map.Picture);
        var (size, scale) = (spot.Size, ink.Scale);
        var em = size * scale;
        const double rim = 0.3; // khung mực chừa 0,6 điểm mỗi bên, lấy hết thì phạm vào chữ đứng sát
        var old = parts.Select(p => (Left: ink.Column(p.Cover.Area.X + rim), Right: ink.Column(p.Cover.Area.Right - rim))).ToList();
        var first = old[0].Left;
        var end = Math.Max(old[^1].Right, ink.End(ink.Column(spot.Tail!.Value.End), look.Foot, em));

        // Các mảnh giữ lại và khoảng dời (điểm ảnh) của từng mảnh.
        var (kept, texts, shift) = (new List<(int From, int To, int By)>(), new List<PdfPatchText>(), 0.0);
        for (var i = 0; i < parts.Count; i++)
        {
            var cover = parts[i].Cover;
            texts.AddRange((parts[i].Texts ?? [new PdfPatchText(cover.X, cover.Y, cover.Text, cover.Style)]).Select(t => t with { X = t.X + shift }));
            shift += parts[i].Shift;
            kept.Add((old[i].Right, i + 1 < parts.Count ? Math.Max(old[i].Right, old[i + 1].Left) : end, (int)Math.Round(shift * scale)));
        }

        // Dòng scan hay hơi nghiêng: đi dọc dòng, đo lại chân chữ và chiều cao ở từng khúc.
        var (ceiling, floor) = ink.Rules(first, end, look.Foot, em);
        (ceiling, floor) = (Math.Min(ceiling, look.Top), Math.Max(floor, look.Bottom));
        var (step, foot, tall) = (Math.Max(12, (int)(2 * em)), look.Foot, Math.Max(em, look.Size * scale));
        var bands = new List<(int From, int To, int Top, int Bottom, int Foot)>();
        for (var from = first; from < end; from += step)
        {
            var to = Math.Min(end, from + step);
            foot = ink.Foot(from, to, foot, em, ceiling, floor, reach: 0.12);
            var (top, bottom) = ink.Heights(from, to, foot, tall, ceiling, floor);
            bands.Add((from, to, top, bottom, foot));
        }

        bands[0] = bands[0] with { Top = Math.Min(bands[0].Top, look.Top), Bottom = Math.Max(bands[0].Bottom, look.Bottom) };
        var smooth = bands.Select((b, i) =>
        {
            var near = bands.Skip(Math.Max(0, i - 1)).Take(i == 0 ? 2 : 3).ToList();
            return b with { Top = Math.Max(Math.Min(ceiling, b.Top), near.Min(n => n.Top) - 2), Bottom = Math.Min(Math.Max(floor, b.Bottom), near.Max(n => n.Bottom) + 2) };
        }).Select(b => b with { Top = Math.Max(0, b.Top), Bottom = Math.Min(picture.Height, b.Bottom) }).ToList();

        var (source, pixels) = (picture.Pixels, (byte[])picture.Pixels.Clone());
        foreach (var band in smooth)
        {
            var paper = Paper(ink, band.From, band.To, band.Top, band.Bottom);
            for (var y = band.Top; y < band.Bottom; y++)
            {
                for (var x = band.From; x < band.To; x++)
                {
                    paper.CopyTo(pixels, (y * picture.Width + x) * 4);
                }
            }
        }

        foreach (var (from, to, by) in kept)
        {
            foreach (var band in smooth)
            {
                var (left, right) = (Math.Max(Math.Max(from, band.From), -by), Math.Min(Math.Min(to, band.To), picture.Width - by));
                for (var y = band.Top; y < band.Bottom && right > left; y++)
                {
                    Array.Copy(source, (y * picture.Width + left) * 4, pixels, (y * picture.Width + left + by) * 4, (right - left) * 4);
                }
            }
        }

        var moves = new List<PdfPatchMove>();
        foreach (var band in smooth)
        {
            void Add(int from, int to, double? by)
            {
                if (Math.Min(to, band.To) is var right && Math.Max(from, band.From) is var left && right > left)
                {
                    moves.Add(new PdfPatchMove(new PdfRect(ink.X(left), ink.Y(band.Foot) - 0.6 * size, (right - left) / scale, size), by));
                }
            }

            for (var i = 0; i < parts.Count; i++)
            {
                Add(old[i].Left, old[i].Right, null);
                Add(kept[i].From, kept[i].To, kept[i].By / scale);
            }
        }

        var (x1, x2, y1, y2) = (Math.Max(0, first - 2), Math.Min(picture.Width, Math.Max(end, end + kept[^1].By) + 2), smooth.Min(b => b.Top), smooth.Max(b => b.Bottom));
        return parts[0].Cover with { Patch = new PdfPatch(Cut(picture, pixels, x1, y1, x2, y2), texts, moves) };
    }

    /// <summary>Màu giấy của một khúc, lấy mức giữa của các điểm không dính mực.</summary>
    private static byte[] Paper(InkMap ink, int left, int right, int top, int bottom)
    {
        var (pixels, width) = (ink.Picture.Pixels, ink.Width);
        var all = (from y in Enumerable.Range(top, Math.Max(0, bottom - top)) from x in Enumerable.Range(left, Math.Max(0, right - left)) select y * width + x).ToList();
        var clean = all.Where(i => ink.Dark[i] == 0).ToList();
        clean = clean.Count > 0 ? clean : all;
        byte Middle(int channel) => clean.Count == 0 ? (byte)255 : clean.Select(i => pixels[i * 4 + channel]).Order().ElementAt(clean.Count / 2);
        return [Middle(0), Middle(1), Middle(2), 255];
    }

    private static PdfPicture Cut(PdfPicture picture, byte[] pixels, int left, int top, int right, int bottom)
    {
        var (width, height) = (right - left, bottom - top);
        var cut = new byte[width * height * 4];
        for (var y = 0; y < height; y++)
        {
            Array.Copy(pixels, ((top + y) * picture.Width + left) * 4, cut, y * width * 4, width * 4);
        }

        // Lúc chụp, góc mảnh được làm tròn tới điểm ảnh; tính lại đúng như vậy thì đặt lên mới khít với ảnh bên dưới.
        var scale = (int)(picture.Bounds.Width * InkDpi / 72) == picture.Width ? InkDpi / 72 : picture.Width / picture.Bounds.Width;
        var bounds = new PdfRect(((int)(picture.Bounds.X * scale) + left) / scale, ((int)(picture.Bounds.Y * scale) + top) / scale, width / scale, height / scale);
        return new PdfPicture(width, height, cut, bounds) { Jpeg = Compress(cut, width, height) };
    }

    private static byte[]? Compress(byte[] pixels, int width, int height)
    {
#if WINDOWS
        return new Services.JpegEncoder().Encode(pixels, width, height, isGray: false, 0.9); // để nguyên điểm ảnh thì mỗi dòng làm file nặng thêm vài trăm KB
#else
        return null;
#endif
    }
}
