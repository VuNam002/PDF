using static PdfTricc.Infrastructure.Pdf.PdfiumNative;

namespace PdfTricc.Infrastructure.Pdf;

/// <summary>Bỏ, thêm, dịch và co giãn các đối tượng trên một trang đang mở. Trang phải được giữ mở tới khi đóng file.</summary>
internal sealed class ChangeObjects : PdfiumEdit
{
    private readonly IntPtr _page;
    private readonly List<(IntPtr Object, int Index)> _removed;
    private readonly List<IntPtr> _added;
    private readonly List<(IntPtr Object, Matrix Before, Matrix After)> _moved;
    private readonly Matrix? _clip; // phép dời áp cho cả khung cắt của các đối tượng dời chỗ
    private readonly int _at;
    private bool _applied;

    public ChangeObjects(IntPtr page, List<(IntPtr, int)> removed, List<IntPtr> added, List<(IntPtr, Matrix, Matrix)> moved, Matrix? clip = null)
    {
        _page = page;
        _removed = removed;
        _added = added;
        _moved = moved;
        _clip = clip;
        _at = removed.Count > 0 ? _removed.Min(r => r.Index) : FPDFPage_CountObjects(page);
    }

    /// <summary>Các cụm liên quan đang nằm trên trang.</summary>
    public IEnumerable<IntPtr> Touched => _moved.Select(m => m.Object).Concat(_applied ? _added : _removed.Select(r => r.Object));

    public IReadOnlyList<IntPtr> Added => _added;

    public static ChangeObjects ForText(IntPtr document, IntPtr page, EmbeddedFonts fonts, TextRow? row, TextPlan plan)
    {
        var added = new List<IntPtr>();
        if (plan.Cover is { } cover)
        {
            var rect = FPDFPageObj_CreateNewRect(cover.Area.E, cover.Area.F, cover.Area.A, cover.Area.D);
            FPDFPath_SetDrawMode(rect, 1, 0);
            FPDFPageObj_SetFillColor(rect, cover.Color.R, cover.Color.G, cover.Color.B, cover.Color.A);
            added.Add(rect);
        }

        foreach (var piece in plan.Added)
        {
            var source = piece.Source >= 0 ? row!.Runs[piece.Source] : null;
            var obj = FPDFPageObj_CreateTextObj(document, piece.Font is null ? source!.Font : fonts.Get(piece.Font), piece.FontSize);
            if (obj == IntPtr.Zero || FPDFText_SetText(obj, piece.Text) == 0)
            {
                throw new InvalidOperationException("PDFium không tạo được chữ mới.");
            }

            var matrix = piece.Matrix;
            var (r, g, b, a) = piece.Color;
            FPDFPageObj_SetMatrix(obj, ref matrix);
            FPDFPageObj_SetFillColor(obj, r, g, b, a);
            if (source is { RenderMode: > 0 })
            {
                // Chữ tô viền để giả đậm.
                FPDFTextObj_SetTextRenderMode(obj, source.RenderMode);
                FPDFPageObj_SetStrokeColor(obj, r, g, b, a);
                if (FPDFPageObj_GetStrokeWidth(source.Object, out var width) != 0)
                {
                    FPDFPageObj_SetStrokeWidth(obj, width);
                }
            }

            added.Add(obj);
        }

        var moved = plan.Moved.Where(m => Math.Abs(m.Shift) > 0.001).Select(m =>
        {
            var run = row!.Runs[m.Run];
            var after = run.Matrix with { E = (float)(run.Matrix.E + m.Shift * run.Direction.X), F = (float)(run.Matrix.F + m.Shift * run.Direction.Y) };
            return (run.Object, run.Matrix, after);
        });
        return new ChangeObjects(page, [.. plan.Removed.Select(i => (row!.Runs[i].Object, row.Runs[i].Index)).OrderBy(r => r.Index)], added, [.. moved]);
    }

    public override void Apply(IntPtr document)
    {
        Put();
        Write();
    }

    /// <summary>Đổi các đối tượng trên trang mà chưa ghi vào nội dung file: đủ để vẽ ra xem.</summary>
    public void Put()
    {
        foreach (var (obj, _) in _removed)
        {
            FPDFPage_RemoveObject(_page, obj);
        }

        for (var i = 0; i < _added.Count; i++)
        {
            FPDFPage_InsertObjectAtIndex(_page, _added[i], (nuint)(_at + i));
        }

        foreach (var (obj, _, after) in _moved)
        {
            var matrix = after;
            FPDFPageObj_SetMatrix(obj, ref matrix);
            MoveClip(obj, _clip);
        }

        _applied = true;
    }

    public override void Revert(IntPtr document)
    {
        TakeBack();
        Write();
    }

    /// <summary>Đảo lại <see cref="Put"/>, cũng không ghi vào nội dung file.</summary>
    public void TakeBack()
    {
        foreach (var obj in _added)
        {
            FPDFPage_RemoveObject(_page, obj);
        }

        foreach (var (obj, index) in _removed)
        {
            FPDFPage_InsertObjectAtIndex(_page, obj, (nuint)index);
        }

        foreach (var (obj, before, _) in _moved)
        {
            var matrix = before;
            FPDFPageObj_SetMatrix(obj, ref matrix);
            MoveClip(obj, _clip?.Invert());
        }

        // PDFium không ghi lại hình về đúng chỗ lúc mở file, dù nội dung trong file đang là chỗ mới: gỡ ra rồi đặt lại thì mới ghi.
        var moved = _moved.Select(m => m.Object).ToHashSet();
        foreach (var (obj, index) in Enumerable.Range(0, FPDFPage_CountObjects(_page)).Select(i => (FPDFPage_GetObject(_page, i), i)).Where(o => moved.Contains(o.Item1)).ToList())
        {
            FPDFPage_RemoveObject(_page, obj);
            FPDFPage_InsertObjectAtIndex(_page, obj, (nuint)index);
        }

        _applied = false;
    }

    public override void Dispose()
    {
        // Cụm nào không còn trên trang thì mình giữ, phải tự giải phóng.
        foreach (var obj in _applied ? _removed.Select(r => r.Object) : _added)
        {
            FPDFPageObj_Destroy(obj);
        }
    }

    private static void MoveClip(IntPtr obj, Matrix? by)
    {
        if (by is { } m)
        {
            FPDFPageObj_TransformClipPath(obj, m.A, m.B, m.C, m.D, m.E, m.F);
        }
    }

    private void Write()
    {
        if (FPDFPage_GenerateContent(_page) == 0)
        {
            throw new InvalidOperationException("PDFium không ghi lại được nội dung trang.");
        }
    }
}
