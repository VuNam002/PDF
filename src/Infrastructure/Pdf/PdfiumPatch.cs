using PdfTricc.Application.Common.Models;
using static PdfTricc.Infrastructure.Pdf.PdfiumNative;

namespace PdfTricc.Infrastructure.Pdf;

/// <summary>Thay vài chỗ trong các dòng chữ của ảnh scan: đặt hình mới của dòng lên, gõ chữ mới, và dời lớp chữ ẩn theo để vẫn tìm, chép được.</summary>
internal static class PdfiumPatch
{
    private readonly record struct Letter(string Text, double X, double Y, double Middle, double Foot);

    /// <returns>null nếu ghi lại trang sẽ làm hỏng trang.</returns>
    /// <exception cref="MissingGlyphException">Không phông nào có một ký tự của chữ mới.</exception>
    public static ChangeObjects? Create(PageContext context, EmbeddedFonts fonts, PdfiumTextEditor editor, IReadOnlyList<PdfPatch> patches)
    {
        var (page, size) = (context.Page, context.Size);
        var toDisplay = PdfiumItems.DisplayMatrix(page, size);
        var toPage = toDisplay.Invert();
        var moves = patches.SelectMany(p => p.Moves).ToList();
        var index = Enumerable.Range(0, FPDFPage_CountObjects(page)).ToDictionary(i => FPDFPage_GetObject(page, i));

        // Miếng che cũ trong dòng đã nằm sẵn trong hình mới; chữ ẩn dưới nó là chữ đã bị thay từ trước.
        var covers = index.Keys.Where(o => FPDFPageObj_GetType(o) == ObjectPath && PdfiumMarks.HasMark(o, PdfiumMarks.CoverName))
            .Select(o => (Object: o, Area: PdfiumItems.BoundsOf(o, toDisplay))).Where(c => c.Area is { } a && moves.Exists(m => m.Area.Contains(a.X + a.Width / 2, a.Y + 0.75 * a.Height))).ToList();
        var (removed, moved, rebuilt) = (covers.Select(c => c.Object).ToHashSet(), new List<(IntPtr Object, Matrix Before, Matrix After)>(), new List<(TextRun Run, string Text, double X, double Y, double Width, double By)>());
        foreach (var (run, letters) in Read(page, size))
        {
            var zones = new List<PdfPatchMove?>();
            foreach (var letter in letters)
            {
                var zone = string.IsNullOrWhiteSpace(letter.Text) && zones.Count > 0 ? zones[^1] : moves.Find(m => m.Area.Contains(letter.Middle, letter.Foot));
                zones.Add(zone is not null && covers.Exists(c => c.Area!.Value.Contains(letter.Middle, letter.Foot - 1)) ? zone with { By = null } : zone);
            }

            if (zones.TrueForAll(z => z is null))
            {
                continue;
            }

            var isHidden = run.RenderMode == RenderInvisible;
            if (!isHidden && zones.Contains(null))
            {
                return null; // cụm chữ thật nằm vắt qua mép vùng thay
            }

            if (isHidden && zones.TrueForAll(z => z?.By is { } by && by == zones[0]!.By))
            {
                var by = zones[0]!.By!.Value;
                moved.Add((run.Object, run.Matrix, run.Matrix with { E = (float)(run.Matrix.E + by * toPage.A), F = (float)(run.Matrix.F + by * toPage.B) }));
                continue;
            }

            // Chỉ một phần của cụm bị thay, hoặc là chữ thật nay đã thành hình: ghi lại từng đoạn còn giữ thành chữ ẩn.
            removed.Add(run.Object);
            for (int from = 0, to; from < letters.Count; from = to)
            {
                for (to = from + 1; to < letters.Count && zones[to]?.By == zones[from]?.By && zones[to] is null == zones[from] is null; to++)
                {
                }

                if (zones[from] is null or { By: not null })
                {
                    var end = to < letters.Count ? run.Along(letters[to].X, letters[to].Y) : run.End;
                    rebuilt.Add((run, string.Concat(letters.Skip(from).Take(to - from).Select(l => l.Text)), letters[from].X, letters[from].Y, end - run.Along(letters[from].X, letters[from].Y), zones[from]?.By ?? 0));
                }
            }
        }

        var old = removed.Select(o => (Object: o, Index: index[o])).OrderBy(o => o.Index).ToList();
        var lost = PdfiumTrial.Letters(page, removed).SelectMany(l => Enumerable.Repeat(l.Key, l.Value)).ToList();
        if (!context.IsSafe((_, target, _) => PdfiumTrial.Twins(page, target) is { } twins
            ? new ChangeObjects(target, [.. old.Select(o => (twins[o.Object], o.Index))], [PdfiumItems.Speck()], [.. moved.Select(m => (twins[m.Object], m.Before, m.After))], atEnd: true) : null, lost))
        {
            return null;
        }

        var typed = patches.Select(p => p.Texts.Where(t => !string.IsNullOrWhiteSpace(t.Text)).SelectMany(editor.Type).ToList()).ToList();
        var added = new List<IntPtr>();
        foreach (var (patch, texts) in patches.Zip(typed))
        {
            var (image, at) = (PdfiumItems.NewImage(context.Document, patch.Picture), patch.Picture.Bounds);
            var matrix = new Matrix((float)at.Width, 0, 0, (float)-at.Height, (float)at.X, (float)at.Bottom).Then(toPage);
            FPDFPageObj_SetMatrix(image, ref matrix);
            added.Add(image);
            added.AddRange(texts);
        }

        var hidden = rebuilt.Where(r => !string.IsNullOrWhiteSpace(r.Text)).Select(r => Hide(context.Document, fonts.Get(SystemFont.Hollow), r.Run, r.Text, r.X + r.By * toPage.A, r.Y + r.By * toPage.B, r.Width)).ToList();
        added.AddRange(hidden);
        if (removed.Any(o => PdfiumMarks.HasMark(o, PdfiumHiddenText.Mark)))
        {
            // Dấu “trang đã đọc kỹ” nằm trên một cụm chữ ẩn: bỏ cụm đó thì chuyển dấu sang cụm khác, không thì trang bị đọc lại.
            var heir = hidden.Concat(index.Keys.Where(o => !removed.Contains(o) && FPDFPageObj_GetType(o) == ObjectText && FPDFTextObj_GetTextRenderMode(o) == RenderInvisible)).FirstOrDefault();
            if (heir != IntPtr.Zero)
            {
                FPDFPageObj_AddMark(heir, PdfiumHiddenText.Mark);
            }
        }

        return new ChangeObjects(page, old, added, moved, atEnd: true);
    }

    /// <summary>Từng ký tự của các cụm chữ, kể cả chữ ẩn. X, Y là toạ độ trong file; Middle, Foot là giữa và chân ký tự trên trang đang hiện.</summary>
    private static List<(TextRun Run, List<Letter> Letters)> Read(IntPtr page, PdfPageSize size)
    {
        var runs = PdfiumPageText.Rows(page).Concat(PdfiumPageText.HiddenRows(page)).SelectMany(r => r.Runs).DistinctBy(r => r.Object).ToDictionary(r => r.Object, r => (Run: r, Letters: new List<Letter>()));
        var text = FPDFText_LoadPage(page);
        for (var i = 0; i < FPDFText_CountChars(text); i++)
        {
            var unicode = FPDFText_GetUnicode(text, i);
            if (FPDFText_IsGenerated(text, i) != 1 && runs.TryGetValue(FPDFText_GetTextObject(text, i), out var known))
            {
                FPDFText_GetCharOrigin(text, i, out var x, out var y);
                known.Letters.Add(new Letter(PdfiumPageText.Ligature(known.Run.Object, unicode) ?? (unicode is < 32 or > 0xFFFF ? "?" : ((char)unicode).ToString()), x, y, 0, 0));
            }
        }

        FPDFText_ClosePage(text);
        foreach (var (run, letters) in runs.Values)
        {
            for (var i = 0; i < letters.Count; i++)
            {
                var (here, direction) = (letters[i], run.Direction);
                var start = run.Along(here.X, here.Y);
                var half = ((i + 1 < letters.Count ? run.Along(letters[i + 1].X, letters[i + 1].Y) : run.End) - start) / 2;
                var (middle, foot) = PdfiumPageText.ToDisplay(page, size, here.X + half * direction.X, here.Y + half * direction.Y);
                letters[i] = here with { Middle = middle, Foot = foot };
            }
        }

        return [.. runs.Values.Where(r => r.Letters.Count > 0)];
    }

    private static IntPtr Hide(IntPtr document, IntPtr font, TextRun like, string text, double x, double y, double width)
    {
        text = string.Concat(text.Select(c => SystemFont.Hollow.Has(c) ? c : '?'));
        var natural = text.Sum(c => FPDFFont_GetGlyphWidth(font, c, like.FontSize, out var w) != 0 ? w : 0);
        var stretch = (float)(Math.Max(0.1, width) / Math.Max(0.1, natural));
        var obj = FPDFPageObj_CreateTextObj(document, font, like.FontSize);
        if (obj == IntPtr.Zero || FPDFText_SetText(obj, text) == 0)
        {
            throw new InvalidOperationException("PDFium không tạo được chữ ẩn.");
        }

        var matrix = new Matrix((float)like.Direction.X * stretch, (float)like.Direction.Y * stretch, like.Matrix.C, like.Matrix.D, (float)x, (float)y);
        FPDFPageObj_SetMatrix(obj, ref matrix);
        FPDFTextObj_SetTextRenderMode(obj, RenderInvisible);
        return obj;
    }
}
