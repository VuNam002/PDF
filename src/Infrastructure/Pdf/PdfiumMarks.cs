using System.Runtime.InteropServices;
using System.Text;
using PdfTricc.Application.Common.Models;
using static PdfTricc.Infrastructure.Pdf.PdfiumNative;

namespace PdfTricc.Infrastructure.Pdf;

/// <summary>Số trang, đầu/chân trang, hình mờ, viền trang. Đánh dấu bằng marked content nên mở lại file vẫn nhận ra để thay hoặc bỏ.</summary>
internal static class PdfiumMarks
{
    private const double Slant = 0.21;

    private static string NameOf(PdfMarkKind kind) => "Tricc" + kind;

    public static List<(IntPtr Object, int Index)> Find(IntPtr page, PdfMarkKind kind)
    {
        var name = NameOf(kind);
        return [.. Enumerable.Range(0, FPDFPage_CountObjects(page)).Select(i => (Object: FPDFPage_GetObject(page, i), i)).Where(o => HasMark(o.Object, name))];
    }

    /// <summary>Thay nội dung cũ cùng loại bằng nội dung mới; null nếu sửa sẽ làm hỏng trang.</summary>
    public static ChangeObjects? Replace(PageContext context, EmbeddedFonts fonts, PdfMarkKind kind, PdfPageMark mark)
    {
        var old = Find(context.Page, kind);
        var letters = PdfiumTrial.Letters(context.Page, old.Select(o => o.Object).ToHashSet());
        if (!context.IsSafe((_, target, _) => Find(target, kind) is var same && same.Count == old.Count ? new ChangeObjects(target, same, [PdfiumItems.Speck()], []) : null,
            letters.SelectMany(l => Enumerable.Repeat(l.Key, l.Value))))
        {
            return null;
        }

        var toPage = PdfiumItems.DisplayMatrix(context.Page, context.Size).Invert();
        var added = mark.Shapes.Select(s => PdfiumShapes.Build(s, toPage)).ToList();
        added.AddRange(mark.Texts.Where(t => !string.IsNullOrWhiteSpace(t.Text)).Select(t => Build(context, fonts, t, toPage)));
        added.ForEach(o => FPDFPageObj_AddMark(o, NameOf(kind)));
        return new ChangeObjects(context.Page, old, added, []);
    }

    private static IntPtr Build(PageContext context, EmbeddedFonts fonts, PdfStamp stamp, Matrix toPage)
    {
        var text = stamp.Text.Normalize(NormalizationForm.FormC);
        var font = PdfiumTextEditor.Pick(stamp.Style.Family, stamp.Style.Bold, stamp.Style.Italic, text);
        var handle = fonts.Get(font);
        var width = text.Sum(c => FPDFFont_GetGlyphWidth(handle, c, 1000, out var w) != 0 ? w / 1000.0 : 0);
        var (cos, sin) = (Math.Cos(stamp.Angle * Math.PI / 180), Math.Sin(stamp.Angle * Math.PI / 180));
        var page = context.Size;

        // Cả dòng chữ phải nằm trong trang theo cả hai chiều.
        var most = Math.Min((page.Width - 2 * stamp.Margin) / Math.Max(0.01, width * Math.Abs(cos) + Math.Abs(sin)), (page.Height - 2 * stamp.Margin) / Math.Max(0.01, width * Math.Abs(sin) + Math.Abs(cos)));
        var size = Math.Max(1, Math.Min(stamp.Style.Size, most));
        var length = width * size;
        var y = stamp.Level switch
        {
            PdfLevel.Top => stamp.Margin + size * 0.75,
            PdfLevel.Bottom => page.Height - stamp.Margin,
            _ => page.Height / 2,
        };
        var x = stamp.Side switch
        {
            PdfSide.Left => stamp.Margin,
            PdfSide.Right => page.Width - stamp.Margin - length,
            _ => page.Width / 2,
        };
        if (stamp.Side == PdfSide.Center)
        {
            (x, y) = (x - cos * length / 2, y + sin * length / 2);
        }

        if (stamp.Level == PdfLevel.Middle)
        {
            (x, y) = (x + sin * size * 0.35, y + cos * size * 0.35); // giữa chiều cao chữ hoa
        }

        var obj = FPDFPageObj_CreateTextObj(context.Document, handle, (float)size);
        if (obj == IntPtr.Zero || FPDFText_SetText(obj, text) == 0)
        {
            throw new InvalidOperationException("PDFium không tạo được chữ mới.");
        }

        var matrix = new Matrix((float)cos, (float)-sin, (float)-sin, (float)-cos, (float)x, (float)y).Then(toPage);
        if (font.Slant)
        {
            matrix = new Matrix(1, 0, (float)Slant, 1, 0, 0).Then(matrix);
        }

        var color = (uint)stamp.Style.Color;
        FPDFPageObj_SetMatrix(obj, ref matrix);
        FPDFPageObj_SetFillColor(obj, color >> 16 & 255, color >> 8 & 255, color & 255, (uint)Math.Clamp(Math.Round(stamp.Opacity * 255), 0, 255));
        return obj;
    }

    /// <summary>Tên đánh dấu miếng che của “Che và gõ đè”.</summary>
    public const string CoverName = "NPDF_Cover";

    /// <summary>Các miếng che trên trang, theo toạ độ đang hiện.</summary>
    public static IReadOnlyList<PdfRect> Covers(IntPtr page, PdfPageSize size)
    {
        var result = new List<PdfRect>();
        for (var i = 0; i < FPDFPage_CountObjects(page); i++)
        {
            var obj = FPDFPage_GetObject(page, i);
            if (FPDFPageObj_GetType(obj) == ObjectPath && HasMark(obj, CoverName) && FPDFPageObj_GetBounds(obj, out var left, out var bottom, out var right, out var top) != 0)
            {
                var (a, b) = (PdfiumPageText.ToDisplay(page, size, left, top), PdfiumPageText.ToDisplay(page, size, right, bottom));
                result.Add(new PdfRect(Math.Min(a.X, b.X), Math.Min(a.Y, b.Y), Math.Abs(a.X - b.X), Math.Abs(a.Y - b.Y)));
            }
        }

        return result;
    }

    public static bool HasMark(IntPtr obj, string name)
    {
        for (var i = 0; i < FPDFPageObj_CountMarks(obj); i++)
        {
            var buffer = new byte[128];
            if (FPDFPageObjMark_GetName(FPDFPageObj_GetMark(obj, (uint)i), buffer, (uint)buffer.Length, out var length) != 0
                && length >= 2 && length <= buffer.Length && Encoding.Unicode.GetString(buffer, 0, (int)length - 2) == name)
            {
                return true;
            }
        }

        return false;
    }
}

/// <summary>Ghi chú và liên kết: nằm trên trang chứ không trong nội dung trang.</summary>
internal sealed record NewAnnotation(string Id, int Subtype, RectF Area, string Value);

internal sealed class ChangeAnnotations(IntPtr page, IReadOnlyList<NewAnnotation> removed, IReadOnlyList<NewAnnotation> added) : PdfiumEdit
{
    private const string OwnPrefix = "tricc-";

    public static string NewId() => OwnPrefix + Guid.NewGuid().ToString("N");

    public override void Apply(IntPtr document) => Change(removed, added);

    public override void Revert(IntPtr document) => Change(added, removed);

    private void Change(IReadOnlyList<NewAnnotation> gone, IReadOnlyList<NewAnnotation> come)
    {
        foreach (var annotation in gone)
        {
            for (var i = FPDFPage_GetAnnotCount(page) - 1; i >= 0; i--)
            {
                if (With(page, i, a => Read(a, "NM")) == annotation.Id)
                {
                    FPDFPage_RemoveAnnot(page, i);
                }
            }
        }

        foreach (var annotation in come)
        {
            Create(annotation);
        }
    }

    private void Create(NewAnnotation annotation)
    {
        var handle = FPDFPage_CreateAnnot(page, annotation.Subtype);
        if (handle == IntPtr.Zero)
        {
            throw new InvalidOperationException("PDFium không tạo được ghi chú.");
        }

        try
        {
            var area = annotation.Area;
            FPDFAnnot_SetRect(handle, ref area);
            FPDFAnnot_SetFlags(handle, 4); // in ra được
            FPDFAnnot_SetStringValue(handle, "NM", annotation.Id);
            if (annotation.Subtype == AnnotationLink)
            {
                FPDFAnnot_SetBorder(handle, 0, 0, 0);
                FPDFAnnot_SetURI(handle, annotation.Value);
                return;
            }

            FPDFAnnot_SetColor(handle, 0, 255, 204, 0, 255);
            FPDFAnnot_SetStringValue(handle, "Contents", annotation.Value);
            FPDFAnnot_SetStringValue(handle, "Name", "Comment");

            // Hình tờ giấy vàng có ba dòng kẻ, vẽ theo toạ độ của trang.
            static string N(float v) => v.ToString("0.##", System.Globalization.CultureInfo.InvariantCulture);
            var (l, b, w, h) = (area.Left, area.Bottom, area.Right - area.Left, area.Top - area.Bottom);
            var icon = new StringBuilder($"1 0.85 0.3 rg 0.55 0.4 0 RG 0.8 w {N(l + 1)} {N(b + 1)} {N(w - 2)} {N(h - 2)} re B 1 w ");
            foreach (var at in new[] { 0.3f, 0.5f, 0.7f })
            {
                icon.Append($"{N(l + w * 0.25f)} {N(b + h * at)} m {N(l + w * 0.75f)} {N(b + h * at)} l S ");
            }

            FPDFAnnot_SetAP(handle, 0, icon.ToString());
        }
        finally
        {
            FPDFPage_CloseAnnot(handle);
        }
    }

    public static List<(PdfNote Note, RectF Area)> ReadNotes(IntPtr page, PdfPageSize size)
    {
        var notes = new List<(PdfNote, RectF)>();
        var toDisplay = PdfiumItems.DisplayMatrix(page, size);
        for (var i = 0; i < FPDFPage_GetAnnotCount(page); i++)
        {
            if (With(page, i, a => FPDFAnnot_GetSubtype(a) == AnnotationText && FPDFAnnot_GetRect(a, out var area) != 0 ? (Id: Read(a, "NM"), Text: Read(a, "Contents"), area) : default) is { Id: { } id } note)
            {
                var (x1, y1) = toDisplay.Map(note.area.Left, note.area.Bottom);
                var (x2, y2) = toDisplay.Map(note.area.Right, note.area.Top);
                notes.Add((new PdfNote(id, new PdfRect(Math.Min(x1, x2), Math.Min(y1, y2), Math.Abs(x2 - x1), Math.Abs(y2 - y1)), note.Text, id.StartsWith(OwnPrefix, StringComparison.Ordinal)), note.area));
            }
        }

        return notes;
    }

    private static T With<T>(IntPtr page, int index, Func<IntPtr, T> read)
    {
        var handle = FPDFPage_GetAnnot(page, index);
        try
        {
            return read(handle);
        }
        finally
        {
            if (handle != IntPtr.Zero)
            {
                FPDFPage_CloseAnnot(handle);
            }
        }
    }

    private static string Read(IntPtr annotation, string key)
    {
        var length = FPDFAnnot_GetStringValue(annotation, key, null, 0);
        if (length <= 2)
        {
            return string.Empty;
        }

        var buffer = new byte[length];
        FPDFAnnot_GetStringValue(annotation, key, buffer, length);
        return Encoding.Unicode.GetString(buffer, 0, (int)length - 2);
    }
}

/// <summary>Thêm trang trắng hoặc bản sao của trang: trang mới nằm cuối file trong bộ nhớ, vị trí hiện ra do danh sách thứ tự quyết định.</summary>
internal sealed class AppendPages(Action<int[]> setOrder, int[] before, int position, int count, Action<IntPtr, int> append) : PdfiumEdit
{
    private int[]? _after;

    public override void Apply(IntPtr document)
    {
        if (_after is null)
        {
            var first = FPDF_GetPageCount(document);
            append(document, first);
            if (FPDF_GetPageCount(document) != first + count)
            {
                throw new InvalidOperationException("Không thêm được trang.");
            }

            _after = [.. before[..position], .. Enumerable.Range(first, count), .. before[position..]];
        }

        setOrder(_after);
    }

    public override void Revert(IntPtr document) => setOrder(before);
}
