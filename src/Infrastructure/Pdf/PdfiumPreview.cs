using System.Text;
using PdfTricc.Application.Common.Models;
using static PdfTricc.Infrastructure.Pdf.PdfiumNative;

namespace PdfTricc.Infrastructure.Pdf;

/// <summary>
/// Vẽ chữ đang gõ (một dòng, cả đoạn, hoặc chữ mới) bằng đúng font và vị trí sẽ ghi vào file. Làm trên bản sao của trang nên file không đổi,
/// dùng tới khi file có thay đổi hoặc chuyển sang chỗ khác. Chỉ gọi khi giữ <see cref="PdfiumEngine.Gate"/>.
/// </summary>
internal sealed class PdfiumPreview : IDisposable
{
    private readonly PageContext _context;
    private readonly PdfTextPlace _place;
    private readonly PdfiumTextEditor _editor; 
    private readonly TextBlock _block; 
    private readonly IntPtr _copy;
    private readonly EmbeddedFonts _fonts;
    private IntPtr _page;
    private TextRow? _copyRow;
    private Dictionary<IntPtr, IntPtr>? _twins; 
    private (int Width, int Top, int Height, byte[] Pixels)? _original; 

    private PdfiumPreview(PageContext context, PdfTextPlace place, PdfiumTextEditor editor)
    {
        (_context, _place, _editor, _block) = (context, place, editor, editor.Find(place));
        _copy = FPDF_CreateNewDocument();
        _fonts = new EmbeddedFonts(_copy);
    }

    /// <summary>null là không xem trước được (chữ xoay…). Ném lỗi nếu dòng chữ đã khác lúc đọc.</summary>
    public static PdfiumPreview? Open(PageContext context, PdfTextPlace place, PdfiumTextEditor editor)
    {
        var preview = new PdfiumPreview(context, place, editor);
        if (preview.Load())
        {
            return preview;
        }

        preview.Dispose();
        return null;
    }

    public bool IsFor(PageContext context, PdfTextPlace place) => context.Page == _context.Page && ReferenceEquals(place, _place);

    public PdfTextPreview? Draw(string text, IReadOnlyList<PdfTextSpan> spans, PdfParagraphFormat? format, int width, int height)
    {
        if (_copyRow is not { } row || _editor.PlanFreely(_block, text, spans, format) is not { } plan)
        {
            return null;
        }

        var tall = Math.Max(row.Runs.Max(r => r.Height), plan.Added.Select(a => a.FontSize * Math.Sqrt(a.Matrix.C * a.Matrix.C + a.Matrix.D * a.Matrix.D)).DefaultIfEmpty(0).Max());
        if (plan.Pushed.Count > 0 && (_twins ??= PdfiumTrial.Twins(_context.Page, _page)) is null)
        {
            return null;
        }

        var pixels = height / _context.Size.Height;
        var baselines = plan.Baselines ?? [row.First.Across];
        var lowest = Math.Min(baselines[^1], _block.Lines[^1].First.Across);
        double Y(double across) => At(row.First.Start, across - row.First.Across).Y;
        var (from, to) = (Y(row.First.Across) - 1.5 * tall, Y(lowest) + 0.8 * tall);
        if (plan.Pushed.Count > 0)
        {
            to = _context.Size.Height; // nội dung bên dưới cũng dời chỗ
        }

        if (_block.Cover is { } area)
        {
            (from, to) = (Math.Min(from, area.Y - 1), Math.Max(to, area.Bottom + 1));
        }

        var top = Math.Clamp((int)(from * pixels), 0, height - 1);
        var bottom = Math.Clamp((int)Math.Ceiling(to * pixels), top + 1, height);
        if (_original is not { } original || original.Width != width || original.Top != top || original.Height != bottom - top)
        {
            _original = original = (width, top, bottom - top, Render(width, height, top, bottom - top));
        }

        using var edit = ChangeObjects.ForText(_copy, _page, _fonts, row, plan, [.. plan.Pushed.Select(p => (_twins![p.Object], p.By))]);
        edit.Put();
        byte[] now;
        List<PdfCaret>? carets;
        try
        {
            now = Render(width, height, top, bottom - top);
            carets = Carets(row, plan, edit, baselines, PdfiumTextEditor.Normalize(text), text);
        }
        finally
        {
            edit.TakeBack();
        }

        if (carets is null)
        {
            return null;
        }

        ClearUnchanged(now, original.Pixels, width, Math.Max(4, (int)Math.Ceiling(2 * pixels)));
        return new PdfTextPreview(width, bottom - top, now, (double)top / height, (double)(bottom - top) / height, carets, PdfiumTextEditor.Styles(_block, text, spans));
    }

    /// <summary>
    /// Chỗ nào không đổi thì để trong suốt, hiện trang thật bên dưới (có cả ô biểu mẫu mà bản sao không có). Xét theo từng ô vuông và che
    /// cả các ô kề bên: màn hình phóng 125%, 150% làm hai lớp lệch nhau chưa tới một điểm ảnh, che sát quá thì lộ viền chữ cũ.
    /// </summary>
    private static void ClearUnchanged(byte[] now, byte[] before, int width, int tile)
    {
        var stride = width * 4;
        var rows = now.Length / stride;
        var (across, down) = ((width + tile - 1) / tile, (rows + tile - 1) / tile);
        var keep = new bool[across * down];
        for (var y = 0; y < rows; y++)
        {
            for (var tx = 0; tx < across; tx++)
            {
                var (from, length) = (y * stride + tx * tile * 4, Math.Min(tile, width - tx * tile) * 4);
                if (now.AsSpan(from, length).SequenceEqual(before.AsSpan(from, length)))
                {
                    continue;
                }

                for (var ky = Math.Max(0, y / tile - 1); ky <= Math.Min(down - 1, y / tile + 1); ky++)
                {
                    for (var kx = Math.Max(0, tx - 1); kx <= Math.Min(across - 1, tx + 1); kx++)
                    {
                        keep[ky * across + kx] = true;
                    }
                }
            }
        }

        for (var y = 0; y < rows; y++)
        {
            for (var tx = 0; tx < across; tx++)
            {
                if (!keep[y / tile * across + tx])
                {
                    now.AsSpan(y * stride + tx * tile * 4, Math.Min(tile, width - tx * tile) * 4).Clear();
                }
            }
        }
    }

    public void Dispose()
    {
        if (_page != IntPtr.Zero)
        {
            FPDF_ClosePage(_page);
            _page = IntPtr.Zero;
        }

        _fonts.Close();
        FPDF_CloseDocument(_copy);
    }

    private bool Load()
    {
        if (FPDF_ImportPagesByIndex(_copy, _context.Document, [_context.PhysicalPage], 1, 0) == 0 || (_page = FPDF_LoadPage(_copy, 0)) == IntPtr.Zero)
        {
            return false;
        }

        _context.Loss.Prevent(_copy, _page);
        _copyRow = _block.Fresh is null ? PdfiumTextEditor.Twin(_page, _block.Lines) : _block.Whole;
        if (_copyRow is null)
        {
            return false;
        }

        // Con trỏ và vùng bôi chọn chỉ vẽ được cho chữ nằm ngang, đọc từ trái sang.
        var (from, to) = (At(_copyRow.First.Start, 0), At(_copyRow.First.Start + 100, 0));
        return to.X - from.X > 50 && Math.Abs(to.Y - from.Y) < 0.5;
    }

    /// <summary>Từ chỗ trên dòng (tính theo hướng chữ) ra toạ độ trên trang đang hiện.</summary>
    private (double X, double Y) At(double along, double up)
    {
        var first = _copyRow!.First;
        var (dx, dy) = first.Direction;
        var across = first.Across + up;
        return PdfiumPageText.ToDisplay(_page, _context.Size, along * dx - across * dy, along * dy + across * dx);
    }

    private unsafe byte[] Render(int width, int height, int top, int rows)
    {
        var pixels = new byte[width * rows * 4];
        fixed (byte* data = pixels)
        {
            PdfiumRaster.Draw(_page, width, height, top, rows, data);
        }

        return pixels;
    }

    /// <summary>Chỗ đứng của con trỏ trước từng ký tự và sau ký tự cuối, đọc từ chữ đã đặt lên trang. null nếu có ký tự không hiện ra.</summary>
    private List<PdfCaret>? Carets(TextRow row, TextPlan plan, ChangeObjects edit, IReadOnlyList<double> baselines, string shown, string typed)
    {
        var objects = row.Runs.Where((_, i) => !plan.Removed.Contains(i)).Select(r => r.Object).Concat(edit.Added).ToHashSet();
        var glyphs = new Dictionary<IntPtr, List<(double Start, double End, int Line, double Size)>>();
        var text = FPDFText_LoadPage(_page);
        for (var i = 0; i < FPDFText_CountChars(text); i++)
        {
            var obj = FPDFText_GetTextObject(text, i);
            var unicode = FPDFText_GetUnicode(text, i);
            var ligature = PdfiumPageText.Ligature(obj, unicode);
            if (FPDFText_IsGenerated(text, i) == 1 || !objects.Contains(obj) || (ligature is null && unicode is (32 or 0xA0 or (> 2 and < 32) or 1)))
            {
                continue;
            }

            FPDFText_GetCharOrigin(text, i, out var x, out var y);
            FPDFPageObj_GetMatrix(obj, out var matrix);
            FPDFTextObj_GetFontSize(obj, out var size);
            FPDFFont_GetGlyphWidth(FPDFTextObj_GetFont(obj), unicode, size, out var width);
            var start = row.First.Along(x, y);
            var stretch = Math.Sqrt(matrix.A * matrix.A + matrix.B * matrix.B);
            if (!glyphs.TryGetValue(obj, out var list))
            {
                glyphs[obj] = list = [];
            }

            var across = -x * row.First.Direction.Y + y * row.First.Direction.X;
            var line = Enumerable.Range(0, baselines.Count).MinBy(n => Math.Abs(baselines[n] - across));
            var tall = size * Math.Sqrt(matrix.C * matrix.C + matrix.D * matrix.D);
            foreach (var letter in ligature ?? " ")
            {
                if (ligature is not null && (FPDFFont_GetGlyphWidth(FPDFTextObj_GetFont(obj), letter, size, out width) == 0 || width <= 0))
                {
                    width = size * 0.29f;
                }

                list.Add((start, start + width * stretch, line, tall));
                start += width * stretch;
            }
        }

        FPDFText_ClosePage(text);
        var letters = glyphs.Values.OrderBy(g => g[0].Line).ThenBy(g => g[0].Start).SelectMany(g => g).ToList();
        if (letters.Count != shown.Count(c => c != ' '))
        {
            return null;
        }

        var stops = new (double At, int Line, double Size)[shown.Length + 1];
        var (last, line0, high, next) = (row.First.Start, 0, (double)row.First.Height, 0);
        for (var i = 0; i < shown.Length;)
        {
            if (shown[i] != ' ')
            {
                (var begin, last, line0, high) = letters[next++];
                stops[i++] = (begin, line0, high);
                continue;
            }

            var end = i;
            while (end < shown.Length && shown[end] == ' ')
            {
                end++;
            }

            for (var from = i; i < end; i++)
            {
                var ahead = letters[next].Line == line0 ? letters[next].Start - last : 0; 
                stops[i] = (last + ahead * (i - from) / (end - from), line0, high);
            }
        }

        stops[^1] = (last, line0, high);
        var space = 0.25 * row.First.Height;
        var carets = new List<PdfCaret>(typed.Length + 1);
        for (var i = 0; i <= typed.Length; i++)
        {
            var at = i;
            if (shown.Length != typed.TrimEnd().Length)
            {
                at = i == 0 ? 0 : char.IsHighSurrogate(typed[i - 1]) ? i - 1 : typed[..i].Normalize(NormalizationForm.FormC).Length;
            }

            var stop = at < stops.Length ? stops[at] : (At: last + (at - shown.Length) * space, Line: line0, Size: high);
            var up = baselines[stop.Line] - row.First.Across;
            var (x, y) = At(stop.At, up);
            carets.Add(new PdfCaret(x, y - 0.9 * stop.Size, y + 0.25 * stop.Size, stop.Line));
        }

        return carets;
    }
}
