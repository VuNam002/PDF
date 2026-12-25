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
    private readonly PdfiumTextEditor _editor; // giữ lại để khỏi dò lại các ký tự có trong font ở mỗi phím gõ
    private readonly TextBlock _block; // trên trang thật
    private readonly IntPtr _copy;
    private readonly EmbeddedFonts _fonts;
    private IntPtr _page;
    private TextRow? _copyRow;
    private (int Width, int Top, int Height, byte[] Pixels)? _original; // dải trang khi chưa sửa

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

    public PdfTextPreview? Draw(string text, IReadOnlyList<PdfTextSpan> spans, int width, int height)
    {
        if (_copyRow is not { } row || _editor.PlanFreely(_block, text, spans) is not { } plan)
        {
            return null;
        }

        var tall = Math.Max(row.Runs.Max(r => r.Height), plan.Added.Select(a => a.FontSize * Math.Sqrt(a.Matrix.C * a.Matrix.C + a.Matrix.D * a.Matrix.D)).DefaultIfEmpty(0).Max());
        var pixels = height / _context.Size.Height;
        var baselines = plan.Baselines ?? [row.First.Across];
        var lowest = Math.Min(baselines[^1], _block.Lines[^1].First.Across);
        double Y(double across) => At(row.First.Start, across - row.First.Across).Y;
        var (from, to) = (Y(row.First.Across) - 1.5 * tall, Y(lowest) + 0.8 * tall);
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

        using var edit = ChangeObjects.ForText(_copy, _page, _fonts, row, plan);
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

        // Chỗ nào không đổi thì để trong suốt, hiện trang thật bên dưới (có cả ô biểu mẫu mà bản sao không có).
        for (var i = 0; i < now.Length; i += 4)
        {
            if (now[i] == original.Pixels[i] && now[i + 1] == original.Pixels[i + 1] && now[i + 2] == original.Pixels[i + 2])
            {
                now[i] = now[i + 1] = now[i + 2] = now[i + 3] = 0;
            }
            else
            {
                now[i + 3] = 255;
            }
        }

        return new PdfTextPreview(width, bottom - top, now, (double)top / height, (double)(bottom - top) / height, carets, PdfiumTextEditor.Styles(_block, text, spans));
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

        PdfiumSpacing.Split(_copy, _page, _context.LossySpacing);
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
            var bitmap = FPDFBitmap_CreateEx(width, rows, BitmapBgrx, (IntPtr)data, width * 4);
            FPDFBitmap_FillRect(bitmap, 0, 0, width, rows, 0xFFFFFFFF);
            FPDF_RenderPageBitmap(bitmap, _page, 0, -top, width, height, 0, RenderAnnotations);
            FPDFBitmap_Destroy(bitmap);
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
            if (FPDFText_IsGenerated(text, i) == 1 || !objects.Contains(obj) || unicode is 32 or 0xA0 or (> 2 and < 32) or 1)
            {
                continue;
            }

            FPDFText_GetCharOrigin(text, i, out var x, out var y);
            FPDFPageObj_GetMatrix(obj, out var matrix);
            FPDFTextObj_GetFontSize(obj, out var size);
            FPDFFont_GetGlyphWidth(FPDFTextObj_GetFont(obj), unicode, size, out var width);
            var start = row.First.Along(x, y);
            if (!glyphs.TryGetValue(obj, out var list))
            {
                glyphs[obj] = list = [];
            }

            var across = -x * row.First.Direction.Y + y * row.First.Direction.X;
            var line = Enumerable.Range(0, baselines.Count).MinBy(n => Math.Abs(baselines[n] - across));
            list.Add((start, start + width * Math.Sqrt(matrix.A * matrix.A + matrix.B * matrix.B), line, size * Math.Sqrt(matrix.C * matrix.C + matrix.D * matrix.D)));
        }

        FPDFText_ClosePage(text);
        var letters = glyphs.Values.OrderBy(g => g[0].Line).ThenBy(g => g[0].Start).SelectMany(g => g).ToList();
        if (letters.Count != shown.Count(c => c != ' '))
        {
            return null;
        }

        // Dấu cách có thể không phải là ký tự trong file: chia đều khoảng hở giữa hai chữ. Ở chỗ xuống dòng thì đứng cuối dòng trên.
        var stops = new (double At, int Line, double Size)[shown.Length + 1];
        var (last, line0, tall, next) = (row.First.Start, 0, (double)row.First.Height, 0);
        for (var i = 0; i < shown.Length;)
        {
            if (shown[i] != ' ')
            {
                (var begin, last, line0, tall) = letters[next++];
                stops[i++] = (begin, line0, tall);
                continue;
            }

            var end = i;
            while (end < shown.Length && shown[end] == ' ')
            {
                end++;
            }

            for (var from = i; i < end; i++)
            {
                var ahead = letters[next].Line == line0 ? letters[next].Start - last : 0; // cuối chuỗi luôn là chữ vì đã bỏ dấu cách thừa
                stops[i] = (last + ahead * (i - from) / (end - from), line0, tall);
            }
        }

        stops[^1] = (last, line0, tall);
        var space = 0.25 * row.First.Height;
        var carets = new List<PdfCaret>(typed.Length + 1);
        for (var i = 0; i <= typed.Length; i++)
        {
            // Bàn phím có thể gõ dấu rời (e + ^); trên trang là một ký tự ghép sẵn.
            var at = i;
            if (shown.Length != typed.TrimEnd().Length)
            {
                at = i == 0 ? 0 : char.IsHighSurrogate(typed[i - 1]) ? i - 1 : typed[..i].Normalize(NormalizationForm.FormC).Length;
            }

            var stop = at < stops.Length ? stops[at] : (At: last + (at - shown.Length) * space, Line: line0, Size: tall);
            var up = baselines[stop.Line] - row.First.Across;
            var (x, y) = At(stop.At, up);
            carets.Add(new PdfCaret(x, y - 0.9 * stop.Size, y + 0.25 * stop.Size, stop.Line));
        }

        return carets;
    }
}
