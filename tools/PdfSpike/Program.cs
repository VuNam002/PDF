using System.Runtime.InteropServices;
using System.Text;
using PdfTricc.Spike;
using static PdfTricc.Spike.Pdfium;

// list <pdf> <trang>
// edit <pdf vào> <pdf ra> <trang> <chữ có trong dòng> <chữ mới> [font thay thế .ttf]
Console.OutputEncoding = Encoding.UTF8;
FPDF_InitLibrary();
try
{
    return args switch
    {
        ["list", var pdf, var page] => List(pdf, int.Parse(page)),
        ["edit", var input, var output, var page, var find, var text, .. var font] => Edit(input, output, int.Parse(page), find, text, font.FirstOrDefault()),
        _ => Fail("Cách dùng: list <pdf> <trang> | edit <vào> <ra> <trang> <chữ cần tìm> <chữ mới> [font thay thế .ttf]"),
    };
}
finally
{
    FPDF_DestroyLibrary();
}

static int Fail(string message)
{
    Console.Error.WriteLine(message);
    return 1;
}

static IntPtr Open(string path)
{
    var doc = FPDF_LoadDocument(path, null);
    return doc != IntPtr.Zero ? doc : throw new InvalidOperationException($"Không mở được {path}, mã lỗi PDFium {FPDF_GetLastError()}");
}

static List<Run> Runs(IntPtr page)
{
    var textPage = FPDFText_LoadPage(page);
    var runs = new List<Run>();
    for (var i = 0; i < FPDFPage_CountObjects(page); i++)
    {
        var obj = FPDFPage_GetObject(page, i);
        if (FPDFPageObj_GetType(obj) != ObjectText) continue;
        FPDFPageObj_GetMatrix(obj, out var m);
        FPDFTextObj_GetFontSize(obj, out var size);
        FPDFPageObj_GetBounds(obj, out var l, out _, out var r, out _);
        runs.Add(new Run(obj, i, TextOf(obj, textPage), FontNameOf(FPDFTextObj_GetFont(obj)), size, m, l, r));
    }

    FPDFText_ClosePage(textPage);
    return runs;
}

// PDF không có khái niệm "dòng": gom các cụm cùng đường chân chữ, sắp theo x, ngắt khi khoảng hở lớn (sang ô khác của bảng).
static List<Line> Lines(IntPtr page)
{
    var lines = new List<Line>();
    foreach (var row in Runs(page).GroupBy(r => Math.Round(r.Matrix.F, 1)).OrderByDescending(g => g.Key))
    {
        var current = new List<Run>();
        foreach (var run in row.OrderBy(r => r.Matrix.E))
        {
            if (current.Count > 0 && run.Matrix.E - current.Max(r => r.Right) > run.Height)
            {
                lines.Add(new Line(current));
                current = [];
            }

            current.Add(run);
        }

        lines.Add(new Line(current));
    }

    return lines;
}

static int List(string pdf, int number)
{
    var doc = Open(pdf);
    var page = FPDF_LoadPage(doc, number - 1);
    foreach (var l in Lines(page))
        Console.WriteLine($"y={l.First.Matrix.F,6:0.0} x={l.Left,5:0.0}..{l.Right,5:0.0} cỡ={l.First.Height,4:0.0} cụm={l.Runs.Count,3} {string.Join("+", l.Runs.Select(r => r.Font).Distinct())} «{l.Text}»");
    FPDF_ClosePage(page);
    FPDF_CloseDocument(doc);
    return 0;
}

static int Edit(string input, string output, int number, string find, string text, string? fallbackFont)
{
    if (Path.GetFullPath(input) == Path.GetFullPath(output)) return Fail("Không ghi đè file gốc.");
    var doc = Open(input);
    var page = FPDF_LoadPage(doc, number - 1);
    var hits = Lines(page).Where(l => l.Text.Contains(find)).ToList();
    if (hits.Count != 1) return Fail($"Cần đúng 1 dòng khớp, tìm thấy {hits.Count}.");
    var old = hits[0];
    Console.WriteLine($"Cũ : «{old.Text}» x={old.Left:0.0}..{old.Right:0.0}");
    if (old.Runs.Select(r => r.Font).Distinct().Count() > 1) return Fail("Dòng có nhiều kiểu chữ, bước thử này chưa xử lý.");

    // Một cụm mới thay cả dòng: giữ điểm đầu, cỡ, màu và thứ tự vẽ của dòng cũ.
    var at = (nuint)old.Runs.Min(x => x.Index);
    var matrix = old.First.Matrix;
    FPDFPageObj_GetFillColor(old.First.Object, out var r, out var g, out var b, out var a);
    Run Place(IntPtr font)
    {
        var obj = FPDFPageObj_CreateTextObj(doc, font, old.First.Size);
        if (obj == IntPtr.Zero || FPDFText_SetText(obj, text) == 0) throw new InvalidOperationException("PDFium từ chối đặt chữ mới.");
        FPDFPageObj_SetMatrix(obj, ref matrix);
        FPDFPageObj_SetFillColor(obj, r, g, b, a);
        if (FPDFPage_InsertObjectAtIndex(page, obj, at) == 0) throw new InvalidOperationException("Không chèn được chữ mới.");
        return Runs(page).Single(x => x.Object == obj);
    }

    // Font thiếu ký tự thì PDFium lặng lẽ bỏ ký tự đó, SetText vẫn báo thành công: phải đọc lại để biết.
    // Bỏ qua dấu cách khi so vì PDFium tự suy ra dấu cách từ khoảng hở.
    static string Letters(string s) => string.Concat(s.Where(c => !char.IsWhiteSpace(c)));
    bool Complete(Run run) => Letters(run.Text) == Letters(text);

    var originalFont = FPDFTextObj_GetFont(old.First.Object);
    foreach (var run in old.Runs) FPDFPage_RemoveObject(page, run.Object);
    var now = Place(originalFont);
    var loaded = IntPtr.Zero;
    if (!Complete(now) && fallbackFont is not null)
    {
        Console.WriteLine($"Font gốc thiếu ký tự, chỉ ra được «{now.Text}». Dùng {Path.GetFileName(fallbackFont)} thay thế.");
        FPDFPage_RemoveObject(page, now.Object);
        FPDFPageObj_Destroy(now.Object);
        var data = File.ReadAllBytes(fallbackFont);
        loaded = FPDFText_LoadFont(doc, data, (uint)data.Length, FontTrueType, 1);
        if (loaded == IntPtr.Zero) return Fail("Không nạp được font thay thế.");
        now = Place(loaded);
    }

    foreach (var run in old.Runs) FPDFPageObj_Destroy(run.Object);
    Console.WriteLine($"Mới: «{now.Text.TrimEnd()}» x={now.Left:0.0}..{now.Right:0.0} {now.Font}");
    if (!Complete(now)) return Fail("Không đủ ký tự, không lưu.");
    if (FPDFPage_GenerateContent(page) == 0) return Fail("Không ghi lại được nội dung trang.");

    using (var file = File.Create(output))
    {
        WriteBlock write = (_, data, size) =>
        {
            var chunk = new byte[size];
            Marshal.Copy(data, chunk, 0, (int)size);
            file.Write(chunk);
            return 1;
        };
        var writer = new FileWrite { Version = 1, Write = write };
        if (FPDF_SaveAsCopy(doc, ref writer, 0) == 0) return Fail("Lưu thất bại.");
        GC.KeepAlive(write);
    }

    if (loaded != IntPtr.Zero) FPDFFont_Close(loaded);
    FPDF_ClosePage(page);
    FPDF_CloseDocument(doc);
    Console.WriteLine($"Đã lưu {output} ({new FileInfo(output).Length / 1024} KB)");
    return 0;
}

internal sealed record Run(IntPtr Object, int Index, string Text, string Font, float Size, Matrix Matrix, float Left, float Right)
{
    /// <summary>Cỡ chữ thật trên trang (điểm).</summary>
    public float Height => Size * MathF.Abs(Matrix.D);
}

internal sealed record Line(List<Run> Runs)
{
    public Run First => Runs[0];
    public string Text => string.Concat(Runs.Select(r => r.Text)).Trim();
    public float Left => Runs.Min(r => r.Left);
    public float Right => Runs.Max(r => r.Right);
}
