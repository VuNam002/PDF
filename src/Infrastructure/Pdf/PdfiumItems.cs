using System.Runtime.InteropServices;
using PdfTricc.Application.Common.Models;
using static PdfTricc.Infrastructure.Pdf.PdfiumNative;

namespace PdfTricc.Infrastructure.Pdf;

/// <summary>Một cụm chữ đã sao chép, đủ để dựng lại y hệt trong cùng file.</summary>
internal sealed record CopiedText(IntPtr Font, float Size, string Text, Matrix Matrix, IntPtr Look);

/// <summary>
/// Nội dung đã sao chép. Chữ được dựng lại thành chữ thật (sửa tiếp được). Ảnh, và chữ không dựng lại được, nằm trong
/// một file phụ, dán ra dưới dạng khối (form XObject) nên giữ nguyên chất lượng và dán nhiều trang chỉ tốn chỗ một lần.
/// </summary>
internal sealed class PdfiumClip : PdfClip
{
    private readonly Dictionary<int, IntPtr> _blocks = [];

    /// <summary>Trang nguồn trong PDFium, -1 nếu không phải từ file này.</summary>
    public int SourcePage { get; init; } = -1;

    /// <summary>Đổi toạ độ trang nguồn ra toạ độ màn hình.</summary>
    public required Matrix ToDisplay { get; init; }

    public IntPtr Extra { get; init; }

    public required IReadOnlyList<(PdfItemKind Kind, PdfRect Bounds, List<CopiedText> Texts, int ExtraPage)> Parts { get; init; }

    /// <summary>Khối ứng với một trang của file phụ, chỉ đưa vào file đang mở một lần.</summary>
    public IntPtr Block(IntPtr document, int extraPage)
    {
        if (!_blocks.TryGetValue(extraPage, out var block))
        {
            block = FPDF_NewXObjectFromPage(document, Extra, extraPage);
            _blocks[extraPage] = block != IntPtr.Zero ? block : throw new InvalidOperationException("PDFium không sao chép được hình.");
        }

        return block;
    }

    public void Close()
    {
        foreach (var block in _blocks.Values)
        {
            FPDF_CloseXObject(block);
        }

        foreach (var text in Parts.SelectMany(p => p.Texts))
        {
            FPDFPageObj_Destroy(text.Look);
        }

        if (Extra != IntPtr.Zero)
        {
            FPDF_CloseDocument(Extra);
        }
    }
}

/// <summary>Chọn, cắt, sao chép, dán, kéo và đổi cỡ (UC03, UC04) trên một trang đang mở.</summary>
internal static class PdfiumItems
{
    /// <summary>Hình phủ gần hết trang là nền (thường là trang scan), không cho bấm nhầm.</summary>
    private const double BackgroundShare = 0.85;

    /// <summary>Bản vẽ kỹ thuật có hàng vạn nét: chỉ cho chọn những nét nằm trên cùng.</summary>
    private const int MaxShapes = 2000;

    private const double ThinShape = 3; // đường kẻ mảnh vẫn phải có khung để kéo và co giãn

    public static IReadOnlyList<PdfPageItem> Read(IntPtr page, PdfPageSize size)
    {
        var items = new List<PdfPageItem>();
        var toDisplay = DisplayMatrix(page, size);
        var whole = new PdfRect(0, 0, size.Width, size.Height);
        for (var (i, left) = (FPDFPage_CountObjects(page) - 1, MaxShapes); i >= 0 && left > 0; i--)
        {
            var obj = FPDFPage_GetObject(page, i);
            if (FPDFPageObj_GetType(obj) == ObjectPath && FPDFPath_GetDrawMode(obj, out var fill, out var stroke) != 0 && (fill != 0 || stroke != 0) && BoundsOf(obj, toDisplay) is { } bounds)
            {
                left--;
                bounds = new PdfRect(bounds.X - Math.Max(0, ThinShape - bounds.Width) / 2, bounds.Y - Math.Max(0, ThinShape - bounds.Height) / 2, Math.Max(ThinShape, bounds.Width), Math.Max(ThinShape, bounds.Height));
                if (bounds.ShareInside(whole) > 0 && whole.ShareInside(bounds) < BackgroundShare)
                {
                    items.Insert(0, new PdfPageItem(PdfItemKind.Shape, bounds, [i]) { Outline = PdfiumShapes.Outline(obj, toDisplay), Filled = fill != 0 });
                }
            }
        }

        for (var i = 0; i < FPDFPage_CountObjects(page); i++)
        {
            var obj = FPDFPage_GetObject(page, i);
            if (FPDFPageObj_GetType(obj) is ObjectImage or ObjectForm && BoundsOf(obj, toDisplay) is { } bounds
                && bounds is { Width: > 1, Height: > 1 } && bounds.ShareInside(whole) > 0 && whole.ShareInside(bounds) < BackgroundShare)
            {
                items.Add(new PdfPageItem(PdfItemKind.Image, bounds, [i]));
            }
        }

        var rows = PdfiumPageText.Rows(page);
        var lines = PdfiumPageText.Lines(page, size, rows);
        items.AddRange(rows.Zip(lines, (row, line) => new PdfPageItem(PdfItemKind.Text, new PdfRect(line.X, line.Y, line.Width, line.Height), [.. row.Runs.Select(r => r.Index)])));
        return items;
    }

    public static ChangeObjects? Delete(PageContext context, IReadOnlyList<PdfPageItem> items)
    {
        var objects = Objects(context.Page, items);
        var letters = PdfiumTrial.Letters(context.Page, objects.Select(o => o.Object).ToHashSet());
        ChangeObjects Create(IntPtr page, IEnumerable<(IntPtr, int)> removed) => new(page, [.. removed.OrderBy(o => o.Item2)], [], []);
        return context.IsSafe((_, target, _) => PdfiumTrial.Match(context.Page, target, objects.Select(o => o.Object)) is { } same
                ? Create(target, same.Select(o => (o, IndexOf(target, o))))
                : null, letters.SelectMany(l => Enumerable.Repeat(l.Key, l.Value)))
            ? Create(context.Page, objects)
            : null;
    }

    public static ChangeObjects? Transform(PageContext context, IReadOnlyList<PdfPageItem> items, PdfRect from, PdfRect to) =>
        Transform(context, items, Between(from, to));

    /// <summary>Xoay quanh tâm theo chiều kim đồng hồ, vẫn nằm trong trang.</summary>
    public static ChangeObjects? Rotate(PageContext context, IReadOnlyList<PdfPageItem> items, int quarterTurns)
    {
        var bounds = items.Select(i => i.Bounds).Aggregate((a, b) => a.Union(b));
        var (cx, cy) = (bounds.X + bounds.Width / 2, bounds.Y + bounds.Height / 2);
        var turns = (quarterTurns % 4 + 4) % 4;
        var (cos, sin) = turns switch { 0 => (1, 0), 1 => (0, 1), 2 => (-1, 0), _ => (0, -1) };
        var (width, height) = turns % 2 == 0 ? (bounds.Width, bounds.Height) : (bounds.Height, bounds.Width);
        var place = new PdfRect(cx - width / 2, cy - height / 2, width, height);
        var inside = place.FitInside(context.Size);
        var turn = new Matrix(1, 0, 0, 1, (float)-cx, (float)-cy).Then(new Matrix(cos, sin, -sin, cos, (float)cx, (float)cy));
        return Transform(context, items, turn.Then(Between(place, inside)));
    }

    private static ChangeObjects? Transform(PageContext context, IReadOnlyList<PdfPageItem> items, Matrix onDisplay)
    {
        var objects = Objects(context.Page, items);
        var toDisplay = DisplayMatrix(context.Page, context.Size);
        var by = toDisplay.Then(onDisplay).Then(toDisplay.Invert());
        ChangeObjects Create(IntPtr page, IEnumerable<IntPtr> moved) => new(page, [], [], [.. moved.Select(o =>
        {
            FPDFPageObj_GetMatrix(o, out var before);
            return (o, before, before.Then(by));
        })], by);
        return context.IsSafe((_, target, _) => PdfiumTrial.Match(context.Page, target, objects.Select(o => o.Object)) is { } same ? Create(target, same) : null, [])
            ? Create(context.Page, objects.Select(o => o.Object))
            : null;
    }

    public static PdfiumClip Copy(PageContext context, IReadOnlyList<PdfPageItem> items)
    {
        var page = context.Page;
        var origins = PdfiumSpacing.Origins(page).ToDictionary(o => o.Object, o => o.Chars);
        var lines = PdfiumPageText.Rows(page).ToDictionary(r => r.First.Index, r => r.Text);
        var parts = new List<(PdfItemKind, PdfRect, List<CopiedText>, int)>();
        var extra = IntPtr.Zero;
        foreach (var item in items)
        {
            var objects = Objects(page, [item]).Select(o => o.Object).ToList();
            List<CopiedText>? texts = null;
            if (item.Kind == PdfItemKind.Text)
            {
                texts = CopyText(context.Document, page, objects, origins);
            }

            if (texts is not null)
            {
                parts.Add((item.Kind, item.Bounds, texts, -1));
                continue;
            }

            if (extra == IntPtr.Zero)
            {
                extra = FPDF_CreateNewDocument();
            }

            parts.Add((item.Kind, item.Bounds, [], AddExtraPage(context, extra, objects)));
        }

        return new PdfiumClip
        {
            Bounds = items.Select(i => i.Bounds).Aggregate((a, b) => a.Union(b)),
            Text = string.Join('\n', items.Where(i => i.Kind == PdfItemKind.Text).OrderBy(i => i.Bounds.Y).ThenBy(i => i.Bounds.X).Select(i => lines.GetValueOrDefault(i.Objects[0], string.Empty))),
            SourcePage = context.PhysicalPage,
            ToDisplay = DisplayMatrix(page, context.Size),
            Extra = extra,
            Parts = parts,
        };
    }

    /// <summary>Hình có phần trong suốt (chữ ký, dấu) thành nội dung dán được.</summary>
    public static PdfiumClip FromPicture(PdfPicture picture, int sourcePage)
    {
        var bounds = picture.Bounds;
        var extra = FPDF_CreateNewDocument();
        try
        {
            AddPicturePage(extra, 0, picture);
        }
        catch
        {
            FPDF_CloseDocument(extra);
            throw;
        }

        return new PdfiumClip
        {
            Bounds = bounds,
            SourcePage = sourcePage,
            ToDisplay = new Matrix(1, 0, 0, -1, (float)bounds.X, (float)bounds.Bottom),
            Extra = extra,
            Parts = [(PdfItemKind.Image, bounds, [], 0)],
        };
    }

    /// <summary>Thêm một trang vừa khít hình.</summary>
    public static void AddPicturePage(IntPtr document, int index, PdfPicture picture)
    {
        var bounds = picture.Bounds;
        var page = FPDFPage_New(document, index, bounds.Width, bounds.Height);
        IntPtr image;
        try
        {
            image = NewImage(document, picture);
        }
        catch
        {
            FPDF_ClosePage(page);
            throw;
        }

        var matrix = new Matrix((float)bounds.Width, 0, 0, (float)bounds.Height, 0, 0);
        FPDFPageObj_SetMatrix(image, ref matrix);
        FPDFPage_InsertObjectAtIndex(page, image, 0);
        FPDFPage_GenerateContent(page);
        FPDF_ClosePage(page);
    }

    /// <summary>Đối tượng hình chưa đặt vào trang nào, rộng và cao một điểm.</summary>
    internal static unsafe IntPtr NewImage(IntPtr document, PdfPicture picture)
    {
        var image = FPDFPageObj_NewImageObj(document);
        fixed (byte* pixels = picture.Pixels)
        {
            int ok;
            if (picture.Jpeg is { } jpeg)
            {
                ok = LoadJpeg(image, jpeg);
            }
            else
            {
                var bitmap = FPDFBitmap_CreateEx(picture.Width, picture.Height, BitmapBgra, (IntPtr)pixels, picture.Width * 4);
                ok = FPDFImageObj_SetBitmap(IntPtr.Zero, 0, image, bitmap);
                FPDFBitmap_Destroy(bitmap);
            }

            if (ok == 0)
            {
                FPDFPageObj_Destroy(image);
                throw new InvalidOperationException("PDFium không nhận được hình.");
            }
        }

        return image;
    }

    // Giữ nguyên ảnh nén JPEG, không thì một tấm ảnh chụp làm file nặng thêm hàng chục MB.
    private static int LoadJpeg(IntPtr image, byte[] jpeg)
    {
        ReadBlock read = (_, position, buffer, size) =>
        {
            if (position + (long)size > jpeg.Length)
            {
                return 0;
            }

            Marshal.Copy(jpeg, (int)position, buffer, (int)size);
            return 1;
        };
        var access = new FileSource { Length = (uint)jpeg.Length, GetBlock = Marshal.GetFunctionPointerForDelegate(read) };
        var ok = FPDFImageObj_LoadJpegFileInline(IntPtr.Zero, 0, image, ref access);
        GC.KeepAlive(read);
        return ok;
    }

    /// <summary>Đặt nội dung đã sao chép lên trên cùng của trang (BR07), nằm gọn trong <paramref name="at"/>.</summary>
    public static ChangeObjects? Paste(PageContext context, PdfiumClip clip, PdfRect at, out IReadOnlyList<PdfPageItem> items)
    {
        items = [];

        if (!context.CanAppend)
        {
            return null;
        }

        var place = Between(clip.Bounds, at);
        var by = clip.ToDisplay.Then(place).Then(DisplayMatrix(context.Page, context.Size).Invert());
        var added = new List<IntPtr>();
        var next = FPDFPage_CountObjects(context.Page);
        var result = new List<PdfPageItem>();
        foreach (var (kind, bounds, texts, extraPage) in clip.Parts)
        {
            var first = added.Count;
            foreach (var text in texts)
            {
                added.Add(Build(context.Document, text, by));
            }

            if (extraPage >= 0)
            {
                var block = FPDF_NewFormObjectFromXObject(clip.Block(context.Document, extraPage));
                var matrix = by;
                FPDFPageObj_SetMatrix(block, ref matrix);
                added.Add(block);
            }

            var (x, y) = place.Map(bounds.X, bounds.Y);
            result.Add(new PdfPageItem(kind, new PdfRect(x, y, bounds.Width * place.A, bounds.Height * place.D), [.. Enumerable.Range(next + first, added.Count - first)]));
        }

        items = result;
        return new ChangeObjects(context.Page, [], added, []);
    }

    /// <summary>Đổi toạ độ trong file ra toạ độ trên trang đang hiện.</summary>
    internal static Matrix DisplayMatrix(IntPtr page, PdfPageSize size)
    {
        const int far = 1000;
        var origin = PdfiumPageText.ToDisplay(page, size, 0, 0);
        var right = PdfiumPageText.ToDisplay(page, size, far, 0);
        var up = PdfiumPageText.ToDisplay(page, size, 0, far);
        static float Step(double from, double to) => (float)Math.Round((to - from) / far, 3);
        return new Matrix(Step(origin.X, right.X), Step(origin.Y, right.Y), Step(origin.X, up.X), Step(origin.Y, up.Y), (float)origin.X, (float)origin.Y);
    }

    private static Matrix Between(PdfRect from, PdfRect to)
    {
        var (sx, sy) = (to.Width / from.Width, to.Height / from.Height);
        return new Matrix((float)sx, 0, 0, (float)sy, (float)(to.X - from.X * sx), (float)(to.Y - from.Y * sy));
    }

    internal static PdfRect? BoundsOf(IntPtr obj, Matrix toDisplay)
    {
        if (FPDFPageObj_GetBounds(obj, out var left, out var bottom, out var right, out var top) == 0)
        {
            return null;
        }

        var (x1, y1) = toDisplay.Map(left, bottom);
        var (x2, y2) = toDisplay.Map(right, top);
        return new PdfRect(Math.Min(x1, x2), Math.Min(y1, y2), Math.Abs(x2 - x1), Math.Abs(y2 - y1));
    }

    private static List<(IntPtr Object, int Index)> Objects(IntPtr page, IReadOnlyList<PdfPageItem> items)
    {
        var count = FPDFPage_CountObjects(page);
        return [.. items.SelectMany(i => i.Objects).Distinct().Select(i => i >= 0 && i < count
            ? (FPDFPage_GetObject(page, i), i)
            : throw new InvalidOperationException("Nội dung trang đã thay đổi. Hãy chọn lại."))];
    }

    private static int IndexOf(IntPtr page, IntPtr obj) => Enumerable.Range(0, FPDFPage_CountObjects(page)).First(i => FPDFPage_GetObject(page, i) == obj);

    internal static IntPtr Speck()
    {
        var rect = FPDFPageObj_CreateNewRect(0, 0, 1, 1);
        FPDFPath_SetDrawMode(rect, 0, 0);
        return rect;
    }

    private static IntPtr Build(IntPtr document, CopiedText text, Matrix by)
    {
        var obj = FPDFPageObj_CreateTextObj(document, text.Font, text.Size);
        FPDFText_SetText(obj, text.Text);
        var matrix = text.Matrix.Then(by);
        FPDFPageObj_SetMatrix(obj, ref matrix);
        PdfiumSpacing.CopyLook(text.Look, obj);
        return obj;
    }

    /// <summary>null nếu font không cho dựng lại đúng các ký tự này.</summary>
    private static List<CopiedText>? CopyText(IntPtr document, IntPtr page, List<IntPtr> objects, Dictionary<IntPtr, List<(uint Unicode, double X, double Y)>> origins)
    {
        var pieces = objects.Where(origins.ContainsKey).SelectMany(o => PdfiumSpacing.Recreate(document, o, origins[o]).Select(p => (Piece: p, Source: o))).ToList();
        var before = FPDFPage_CountObjects(page);
        const float aside = 5000;
        for (var i = 0; i < pieces.Count; i++)
        {
            Shift(pieces[i].Piece, aside); 
            FPDFPage_InsertObjectAtIndex(page, pieces[i].Piece, (nuint)(before + i)); 
        }

        var texts = PdfiumSpacing.Origins(page).ToDictionary(o => o.Object, o => string.Concat(o.Chars.Select(c => char.ConvertFromUtf32((int)c.Unicode))));
        static string Letters(IEnumerable<char> text) => string.Concat(text.Where(c => !char.IsWhiteSpace(c)).Order());
        var expected = Letters(objects.SelectMany(o => texts.GetValueOrDefault(o, string.Empty)));
        var actual = Letters(pieces.SelectMany(p => texts.GetValueOrDefault(p.Piece, string.Empty)));
        var result = new List<CopiedText>();
        foreach (var (piece, _) in pieces)
        {
            FPDFPage_RemoveObject(page, piece);
            Shift(piece, -aside);
            FPDFPageObj_GetMatrix(piece, out var matrix);
            FPDFTextObj_GetFontSize(piece, out var size);
            result.Add(new CopiedText(FPDFTextObj_GetFont(piece), size, texts.GetValueOrDefault(piece, " "), matrix, piece));
        }

        if (expected == actual && result.Count > 0)
        {
            return result;
        }

        result.ForEach(r => FPDFPageObj_Destroy(r.Look));
        return null;

        static void Shift(IntPtr obj, float by)
        {
            FPDFPageObj_GetMatrix(obj, out var matrix);
            matrix = matrix with { E = matrix.E + by };
            FPDFPageObj_SetMatrix(obj, ref matrix);
        }
    }

    /// <summary>Thêm vào file phụ một trang chỉ còn các đối tượng được chọn; trả về số thứ tự trang.</summary>
    /// <param name="by">Khác null là dời các đối tượng đó, và bỏ ghi chú, liên kết của trang.</param>
    internal static int AddExtraPage(PageContext context, IntPtr extra, List<IntPtr> objects, Matrix? by = null)
    {
        var index = FPDF_GetPageCount(extra);
        var copy = IntPtr.Zero;
        if (FPDF_ImportPagesByIndex(extra, context.Document, [context.PhysicalPage], 1, index) == 0 || (copy = FPDF_LoadPage(extra, index)) == IntPtr.Zero)
        {
            throw new InvalidOperationException("PDFium không sao chép được hình.");
        }

        try
        {
            context.Loss.Prevent(extra, copy);
            var keep = PdfiumTrial.Match(context.Page, copy, objects)?.ToHashSet() ?? throw new InvalidOperationException("Không tách được hình này ra khỏi trang.");
            foreach (var obj in Enumerable.Range(0, FPDFPage_CountObjects(copy)).Select(i => FPDFPage_GetObject(copy, i)).Where(o => !keep.Contains(o)).ToList())
            {
                FPDFPage_RemoveObject(copy, obj);
                FPDFPageObj_Destroy(obj);
            }

            if (by is { } move)
            {
                foreach (var obj in keep)
                {
                    FPDFPageObj_GetMatrix(obj, out var matrix);
                    matrix = matrix.Then(move);
                    FPDFPageObj_SetMatrix(obj, ref matrix);
                    FPDFPageObj_TransformClipPath(obj, move.A, move.B, move.C, move.D, move.E, move.F);
                }

                for (var i = FPDFPage_GetAnnotCount(copy) - 1; i >= 0; i--)
                {
                    FPDFPage_RemoveAnnot(copy, i);
                }
            }

            FPDFPage_GenerateContent(copy);
            return index;
        }
        finally
        {
            FPDF_ClosePage(copy);
        }
    }
}

/// <summary>Trang đang sửa cùng những thứ cần để chạy thử trên bản sao.</summary>
internal sealed record PageContext(IntPtr Document, int PhysicalPage, IntPtr Page, PdfPageSize Size, PageLoss Loss)
{
    public bool IsSafe(Func<IntPtr, IntPtr, EmbeddedFonts, ChangeObjects?> create, IEnumerable<char> removed) =>
        PdfiumTrial.Run(Document, PhysicalPage, Size, Loss, create, removed, []);

    /// <summary>Thêm vào cuối thì PDFium không ghi lại nội dung cũ, nhưng vẫn thử với một khung nhỏ không màu để chắc trang còn nguyên.</summary>
    public bool CanAppend => IsSafe((_, target, _) => new ChangeObjects(target, [], [PdfiumItems.Speck()], []), []);
}

/// <summary>Nhiều thao tác tính là một bước hoàn tác, ví dụ dán vào nhiều trang.</summary>
/// <param name="applied">Các thao tác đã áp dụng sẵn trong lúc lập, nên lần đầu không làm lại.</param>
internal sealed class EditGroup(IReadOnlyList<PdfiumEdit> edits, bool applied = false) : PdfiumEdit
{
    private bool _applied = applied;

    public override void Apply(IntPtr document)
    {
        if (_applied)
        {
            _applied = false;
            return;
        }

        foreach (var edit in edits)
        {
            edit.Apply(document);
        }
    }

    public override void Revert(IntPtr document)
    {
        foreach (var edit in edits.Reverse())
        {
            edit.Revert(document);
        }
    }

    public override void Dispose()
    {
        foreach (var edit in edits)
        {
            edit.Dispose();
        }
    }
}
