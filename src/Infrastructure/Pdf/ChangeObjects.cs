using static PdfTricc.Infrastructure.Pdf.PdfiumNative;

namespace PdfTricc.Infrastructure.Pdf;

/// <summary>Bỏ, thêm, dịch và co giãn các đối tượng trên một trang đang mở. Trang phải được giữ mở tới khi đóng file.</summary>
internal sealed class ChangeObjects : PdfiumEdit
{
    private readonly IntPtr _page;
    private readonly List<(IntPtr Object, int Index)> _removed;
    private readonly List<IntPtr> _added;
    private readonly List<(IntPtr Object, Matrix Before, Matrix After, Matrix? Clip)> _moved; // Clip: phép dời áp cho cả khung cắt
    private readonly List<(int Index, RectF Before, RectF After)> _links = []; // liên kết nằm trên chữ bị đẩy đi
    private readonly int _at;
    private bool _applied;

    public ChangeObjects(IntPtr page, List<(IntPtr, int)> removed, List<IntPtr> added, List<(IntPtr, Matrix, Matrix)> moved, Matrix? clip = null, bool atEnd = false)
    {
        _page = page;
        _removed = removed;
        _added = added;
        _moved = [.. moved.Select(m => (m.Item1, m.Item2, m.Item3, clip))];
        _at = removed.Count > 0 && !atEnd ? _removed.Min(r => r.Index) : FPDFPage_CountObjects(page) - removed.Count;
    }

    /// <summary>Các cụm liên quan đang nằm trên trang.</summary>
    public IEnumerable<IntPtr> Touched => _moved.Select(m => m.Object).Concat(_applied ? _added : _removed.Select(r => r.Object));

    public IReadOnlyList<IntPtr> Added => _added;

    /// <param name="pushed">Như <see cref="TextPlan.Pushed"/>, nhưng là đối tượng của chính trang này.</param>
    public static ChangeObjects ForText(IntPtr document, IntPtr page, EmbeddedFonts fonts, TextRow? row, TextPlan plan, IReadOnlyList<(IntPtr Object, Matrix By)> pushed)
    {
        var added = new List<IntPtr>();
        if (plan.Cover is { } cover)
        {
            var rect = FPDFPageObj_CreateNewRect(cover.Area.E, cover.Area.F, cover.Area.A, cover.Area.D);
            FPDFPath_SetDrawMode(rect, 1, 0);
            FPDFPageObj_SetFillColor(rect, cover.Color.R, cover.Color.G, cover.Color.B, cover.Color.A);
            FPDFPageObj_AddMark(rect, PdfiumMarks.CoverName); // để ô tìm kiếm biết chữ bên dưới đã bị che
            added.Add(rect);
        }

        foreach (var piece in plan.Added)
        {
            var source = piece.Source >= 0 ? row!.Runs[piece.Source] : null;
            var obj = FPDFPageObj_CreateTextObj(document, piece.Font is null ? source!.Font : fonts.Get(piece.Font), piece.FontSize);
            if (obj == IntPtr.Zero || FPDFText_SetText(obj, piece.Text) == 0)
            {
                throw new TextRejectedException();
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
        var edit = new ChangeObjects(page, [.. plan.Removed.Select(i => (row!.Runs[i].Object, row.Runs[i].Index)).OrderBy(r => r.Index)], added, [.. moved]);
        edit._moved.AddRange(pushed.Select(p =>
        {
            FPDFPageObj_GetMatrix(p.Object, out var before);
            return (p.Object, before, before.Then(p.By), (Matrix?)p.By);
        }));
        edit.FindLinks(pushed);
        return edit;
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

        foreach (var (obj, _, after, clip) in _moved)
        {
            var matrix = after;
            FPDFPageObj_SetMatrix(obj, ref matrix);
            MoveClip(obj, clip);
        }

        _links.ForEach(l => Place(l.Index, l.After));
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

        foreach (var (obj, before, _, clip) in _moved)
        {
            var matrix = before;
            FPDFPageObj_SetMatrix(obj, ref matrix);
            MoveClip(obj, clip?.Invert());
        }

        // PDFium không ghi lại hình về đúng chỗ lúc mở file, dù nội dung trong file đang là chỗ mới: gỡ ra rồi đặt lại thì mới ghi.
        var moved = _moved.Select(m => m.Object).ToHashSet();
        foreach (var (obj, index) in Enumerable.Range(0, FPDFPage_CountObjects(_page)).Select(i => (FPDFPage_GetObject(_page, i), i)).Where(o => moved.Contains(o.Item1)).ToList())
        {
            FPDFPage_RemoveObject(_page, obj);
            FPDFPage_InsertObjectAtIndex(_page, obj, (nuint)index);
        }

        _links.ForEach(l => Place(l.Index, l.Before));
        _applied = false;
    }

    private void FindLinks(IReadOnlyList<(IntPtr Object, Matrix By)> pushed)
    {
        for (var i = 0; pushed.Count > 0 && i < FPDFPage_GetAnnotCount(_page); i++)
        {
            var annotation = FPDFPage_GetAnnot(_page, i);
            if (FPDFAnnot_GetSubtype(annotation) == AnnotationLink && FPDFAnnot_GetRect(annotation, out var area) != 0)
            {
                var (x, y) = ((area.Left + area.Right) / 2, (area.Top + area.Bottom) / 2);
                var by = pushed.Where(p => FPDFPageObj_GetType(p.Object) == ObjectText && FPDFPageObj_GetBounds(p.Object, out var left, out var bottom, out var right, out var top) != 0
                    && left <= area.Right && right >= area.Left && y >= bottom - 3 && y <= top + 3).Select(p => (Matrix?)p.By).FirstOrDefault();
                if (by is { } m)
                {
                    var (dx, dy) = ((float)(m.Map(x, y).X - x), (float)(m.Map(x, y).Y - y));
                    _links.Add((i, area, new RectF(area.Left + dx, area.Top + dy, area.Right + dx, area.Bottom + dy)));
                }
            }

            FPDFPage_CloseAnnot(annotation);
        }
    }

    private void Place(int link, RectF area)
    {
        var annotation = FPDFPage_GetAnnot(_page, link);
        FPDFAnnot_SetRect(annotation, ref area);
        FPDFPage_CloseAnnot(annotation);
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
