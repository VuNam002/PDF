using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using PdfTricc.Application.Common.Ai;
using PdfTricc.Application.Common.Interfaces;
using PdfTricc.Application.Common.Models;
using PdfTricc.Application.Common.Ocr;
using PdfTricc.Features.AiChat.Pages;

namespace PdfTricc.Features.Editor.Pages;

/// <summary>Các công cụ sửa file cho trợ lý AI: gọi đúng những gì các nút trên màn hình gọi, nên hoàn tác được và vẫn theo quyền sửa của file.</summary>
public sealed partial class EditorPageViewModel
{
    private const string PagesHelp = "Các trang, ví dụ \"2-5, 8\"";
    private const string ColorHelp = "Màu dạng #RRGGBB";

    /// <summary>Một chỗ có chữ cần tìm.</summary>
    /// <param name="Box">Khung chữ, cao 1,2 lần cỡ chữ, chân chữ ở 0,95 (như dòng chữ thật).</param>
    /// <param name="Room">Bề ngang còn trống tính từ mép trái khung tới chữ kế bên hoặc mép giấy.</param>
    /// <param name="Seen">Chữ đúng như trên trang; ở trang scan thì gồm cả dấu câu dính liền.</param>
    /// <param name="Line">Cả dòng chứa nó.</param>
    /// <param name="Centered">Đang căn giữa theo dòng gần đó, như tên dưới chỗ ký.</param>
    private sealed record Spot(int Page, PdfRect Box, double Room, string Seen, int At, int Length, bool IsPicture, string Line, bool Centered = false)
    {
        public double Size => Box.Height / LineShare;

        public double Baseline => Box.Y + Size * 0.95;
    }

    private IReadOnlyList<ChatToolDef> BuildEditTools() =>
    [
        Define("page_layout", "Xem vị trí từng dòng chữ và khổ của một trang (điểm, 72 điểm = 1 inch, gốc ở góc trên trái). Dùng khi cần toạ độ. Trang scan được nhận dạng tạm để biết vị trí.", false,
            a => $"Xem vị trí chữ trang {Said(a, "page")}", PageLayoutAsync, ("page!", "integer", "Số trang")),
        Define("replace_text", "Thay chữ trên trang. Chữ thật thì sửa thẳng; chữ trong ảnh scan thì tự che chữ cũ bằng màu giấy rồi gõ đè chữ mới đúng chỗ, đúng cỡ (chức năng Che và gõ đè). Không cần OCR trước nếu có số trang. Để replace rỗng là xoá hoặc che chữ đó.", true,
            a => (Str(a, "replace").Length == 0 ? $"Xoá \"{Said(a, "find")}\"" : $"Thay \"{Said(a, "find")}\" bằng \"{Str(a, "replace")}\"") + (Whole(a, "nth") is { } n ? $", chỗ thứ {n}" : Flag(a, "all") == true ? ", tất cả các chỗ" : string.Empty) + OnPages(a), ReplaceTextAsync,
            ("find!", "string", "Chữ đang có trên trang"), ("replace!", "string", "Chữ mới"), ("pages", "string", PagesHelp + ". Bỏ trống là cả file; trang scan chưa nhận dạng thì phải ghi số trang"),
            ("nth", "integer", "Thay chỗ thứ mấy, tính từ 1, từ trên xuống. Khi có nhiều chỗ khớp mà chưa chọn, công cụ sẽ đưa danh sách"), ("all", "boolean", "true chỉ khi người dùng muốn thay mọi chỗ"), ("align", "string", "Chỉ cho trang scan: left hoặc center. Bỏ trống là tự nhận"), ("bold", "boolean", "Chỉ cho trang scan: chữ đậm. Bỏ trống là tự nhận theo chữ cũ"), ("italic", "boolean", "Chỉ cho trang scan: chữ nghiêng"),
            ("size", "number", "Chỉ cho trang scan: cỡ chữ. Bỏ trống là tự khớp chữ cũ"), ("font", "string", "Chỉ cho trang scan: tên phông"), ("color", "string", ColorHelp)) with { CheckAsync = CheckReplaceAsync },
        Define("cover_area", "Che một vùng bằng màu giấy xung quanh rồi gõ chữ lên (Che và gõ đè), theo toạ độ lấy từ page_layout. Dùng khi replace_text không tìm ra chữ. Nội dung cũ chỉ bị che, vẫn còn trong file.", true,
            a => $"Che một vùng ở trang {Said(a, "page")}" + (Str(a, "text") is { Length: > 0 } t ? $" và gõ \"{t}\"" : string.Empty), CoverAreaAsync,
            ("page!", "integer", "Số trang"), ("x!", "number", "Mép trái"), ("y!", "number", "Mép trên"), ("width!", "number", "Bề ngang"), ("height!", "number", "Chiều cao"), ("text", "string", "Chữ gõ đè"),
            ("size", "number", "Cỡ chữ"), ("bold", "boolean", "Chữ đậm"), ("italic", "boolean", "Chữ nghiêng"), ("font", "string", "Tên phông"), ("color", "string", ColorHelp)),
        Define("add_text", "Thêm chữ mới vào trang. Chỉ chỗ bằng x, y, hoặc bằng near (chữ có sẵn) và side.", true,
            a => $"Thêm chữ \"{Said(a, "text")}\" vào trang {Said(a, "page")}", AddTextToolAsync,
            ("page!", "integer", "Số trang"), ("text!", "string", "Chữ cần thêm"), ("x", "number", "Mép trái"), ("y", "number", "Mép trên"), ("near", "string", "Chữ có sẵn trên trang để đặt cạnh"), ("side", "string", "right, below hoặc above (so với near)"),
            ("size", "number", "Cỡ chữ"), ("bold", "boolean", "Chữ đậm"), ("italic", "boolean", "Chữ nghiêng"), ("font", "string", "Tên phông"), ("color", "string", ColorHelp)),
        Define("format_text", "Đổi phông, cỡ, đậm, nghiêng, màu cho cả dòng chứa đoạn chữ. Chỉ với chữ thật, không với ảnh scan.", true,
            a => $"Đổi kiểu dòng chứa \"{Said(a, "find")}\"" + OnPages(a), FormatTextAsync,
            ("find!", "string", "Chữ trong dòng cần đổi"), ("pages", "string", PagesHelp), ("size", "number", "Cỡ chữ"), ("bold", "boolean", "Chữ đậm"), ("italic", "boolean", "Chữ nghiêng"), ("font", "string", "Tên phông"), ("color", "string", ColorHelp)),
        Define("mark_text", "Tô sáng, gạch chân hoặc gạch ngang một đoạn chữ; dùng được cả trên trang scan.", true,
            a => $"{MarkName(a)} \"{Said(a, "find")}\"" + OnPages(a), MarkTextAsync,
            ("find!", "string", "Chữ cần đánh dấu"), ("style!", "string", "highlight, underline hoặc strike"), ("pages", "string", PagesHelp), ("color", "string", ColorHelp)),
        Define("add_note", "Dán một ghi chú lên trang, cạnh đoạn chữ near hoặc ở x, y.", true,
            a => $"Thêm ghi chú vào trang {Said(a, "page")}: \"{Said(a, "text")}\"", AddNoteToolAsync,
            ("page!", "integer", "Số trang"), ("text!", "string", "Nội dung ghi chú"), ("near", "string", "Chữ có sẵn để đặt cạnh"), ("x", "number", "Ngang"), ("y", "number", "Dọc")),
        Define("rotate_pages", "Xoay trang.", true, a => $"Xoay {Said(a, "degrees")}°" + OnPages(a), RotatePagesToolAsync,
            ("pages!", "string", PagesHelp), ("degrees!", "integer", "90, 180, 270 (theo chiều kim đồng hồ) hoặc -90")),
        Define("delete_pages", "Xoá trang.", true, a => "Xoá trang " + Said(a, "pages"), DeletePagesToolAsync, ("pages!", "string", PagesHelp)),
        Define("move_pages", "Chuyển trang tới chỗ khác.", true, a => $"Chuyển trang {Said(a, "pages")} tới trước trang {Said(a, "before")}", MovePagesToolAsync,
            ("pages!", "string", PagesHelp), ("before!", "integer", "Đặt trước trang số mấy (số trang + 1 là cuối file)")),
        Define("duplicate_pages", "Nhân đôi trang, bản sao nằm ngay sau.", true, a => "Nhân đôi trang " + Said(a, "pages"), DuplicatePagesToolAsync, ("pages!", "string", PagesHelp)),
        Define("insert_blank_page", "Thêm một trang trắng.", true, a => $"Thêm trang trắng sau trang {Said(a, "after")}", InsertBlankToolAsync, ("after!", "integer", "Sau trang số mấy (0 là đầu file)")),
        Define("page_numbers", "Đặt số trang cho cả file, hoặc bỏ số trang đã đặt.", true, a => Flag(a, "remove") == true ? "Bỏ số trang" : "Đặt số trang", PageNumbersToolAsync,
            ("place", "string", "bottom-center (mặc định), bottom-right, bottom-left, top-center, top-right, top-left"), ("format", "string", "Mẫu, {n} là số trang, {N} là số cuối, ví dụ \"Trang {n}/{N}\""), ("start", "integer", "Bắt đầu từ số mấy"),
            ("skip_first", "boolean", "Không đánh số trang đầu"), ("remove", "boolean", "true là bỏ số trang")),
        Define("header_footer", "Đặt chữ đầu trang, chân trang, hoặc bỏ đi.", true, a => Flag(a, "remove") == true ? "Bỏ đầu trang, chân trang" : "Đặt đầu trang, chân trang" + OnPages(a), HeaderFooterToolAsync,
            ("header", "string", "Chữ đầu trang"), ("footer", "string", "Chữ chân trang"), ("align", "string", "left, center hoặc right"), ("pages", "string", PagesHelp), ("remove", "boolean", "true là bỏ")),
        Define("watermark", "Đặt chữ mờ lớn chéo trang (hình mờ), hoặc bỏ đi.", true, a => Flag(a, "remove") == true ? "Bỏ hình mờ" : $"Đặt hình mờ \"{Said(a, "text")}\"" + OnPages(a), WatermarkToolAsync,
            ("text", "string", "Chữ mờ"), ("color", "string", ColorHelp), ("pages", "string", PagesHelp), ("remove", "boolean", "true là bỏ")),
        Define("undo", "Hoàn tác các bước sửa gần nhất.", true, a => $"Hoàn tác {Whole(a, "steps") ?? 1} bước", UndoToolAsync, ("steps", "integer", "Số bước, mặc định 1")),
        Define("save_file", "Lưu file. App tự hỏi người dùng nơi lưu nếu là lần đầu.", true, _ => "Lưu file", SaveToolAsync),
        Define("open_tool", "Mở sẵn một chức năng của phần mềm để người dùng làm tiếp bằng tay, khi không công cụ nào khác làm được.", false, a => "Mở chức năng " + Said(a, "name"), OpenToolAsync,
            ("name!", "string", "Một trong: " + string.Join(", ", ToolDoors.Keys))),
    ];

    private static ChatToolDef Define(string name, string about, bool mutates, Func<JsonElement, string> describe, Func<JsonElement, CancellationToken, Task<string>> run, params (string Name, string Type, string About)[] arguments) => new()
    {
        Spec = new ChatTool(name, about, new JsonObject
        {
            ["type"] = "object",
            ["properties"] = new JsonObject(arguments.Select(a => KeyValuePair.Create<string, JsonNode?>(a.Name.TrimEnd('!'), new JsonObject { ["type"] = a.Type, ["description"] = a.About }))),
            ["required"] = new JsonArray([.. arguments.Where(a => a.Name.EndsWith('!')).Select(a => (JsonNode)a.Name.TrimEnd('!'))]),
        }.ToJsonString()),
        Mutates = mutates,
        Describe = describe,
        RunAsync = run,
    };

    // ---- Đọc tham số ----

    private static string Str(JsonElement a, string name) => a.TryGetProperty(name, out var v) ? v.ValueKind switch { JsonValueKind.String => v.GetString()!, JsonValueKind.Null => string.Empty, _ => v.ToString() } : string.Empty;

    private static double? Num(JsonElement a, string name) => double.TryParse(Str(a, name), NumberStyles.Float, CultureInfo.InvariantCulture, out var number) && double.IsFinite(number) ? number : null;

    private static int? Whole(JsonElement a, string name) => Num(a, name) is { } n && Math.Abs(n) < 1_000_000 ? (int)Math.Round(n) : null;

    private static bool? Flag(JsonElement a, string name) => bool.TryParse(Str(a, name), out var on) ? on : null;

    private static string OnPages(JsonElement a) => Str(a, "pages") is { Length: > 0 } pages ? $" (trang {pages})" : " (cả file)";

    private static string MarkName(JsonElement a) => Str(a, "style") switch { "underline" => "Gạch chân", "strike" => "Gạch ngang", _ => "Tô sáng" };

    private static int? ColorOf(JsonElement a) => Str(a, "color") is not { Length: > 0 } text ? null
        : text.TrimStart('#') is { Length: 6 } hex && int.TryParse(hex, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var color) ? color
        : throw new ToolProblem("Màu chưa đúng, hãy ghi dạng #RRGGBB.");

    private static IReadOnlyList<int> PagesOf(JsonElement a, int count) => Str(a, "pages") is not { Length: > 0 } text ? [.. Enumerable.Range(0, count)]
        : PageList.Parse(text, count) ?? throw new ToolProblem($"Số trang chưa đúng. File có {count} trang; ghi như \"2-5, 8\".");

    private static IReadOnlyList<int> NeededPages(JsonElement a, int count) => Str(a, "pages").Length > 0 ? PagesOf(a, count) : throw new ToolProblem("Phải ghi rõ trang nào.");

    private static int PageOf(JsonElement a, int count) => PageArg(a, count) is >= 0 and var page ? page : throw new ToolProblem($"Số trang không hợp lệ. File có {count} trang.");

    private PdfTextStyle StyleOf(JsonElement a, double size) => new(
        Str(a, "font") is { Length: > 0 } font ? engine.FontFamilies.FirstOrDefault(f => f.Equals(font, StringComparison.OrdinalIgnoreCase)) ?? throw new ToolProblem($"Máy không có phông \"{font}\".") : _newTextStyle.Family,
        Math.Clamp(Num(a, "size") ?? size, 1, 500), Flag(a, "bold") ?? false, Flag(a, "italic") ?? false, ColorOf(a) ?? 0);

    /// <summary>Việc không làm được vì lý do cần nói lại cho AI, không phải lỗi phần mềm.</summary>
    private sealed class ToolProblem(string message) : Exception(message);

    /// <summary>Chạy một việc sửa theo đúng các điều kiện của nút bấm trên màn hình.</summary>
    private async Task<string> EditByToolAsync(Func<IPdfDocument, Task<string>> edit)
    {
        if (Document is null)
        {
            throw new ToolProblem("Chưa có file PDF nào mở.");
        }

        if (!CanEdit)
        {
            throw new ToolProblem("Chưa sửa được: " + ViewOnlyText);
        }

        if (!await CommitTextAsync())
        {
            throw new ToolProblem("Người dùng đang gõ dở trên trang. Nhờ họ gõ xong rồi làm lại.");
        }

        if (IsBusy)
        {
            throw new ToolProblem("Phần mềm đang bận việc khác. Chờ xong rồi làm lại.");
        }

        IsBusy = true;
        try
        {
            return Document is { } document ? await edit(document) : throw new ToolProblem("File đã đóng.");
        }
        finally
        {
            IsBusy = false;
        }
    }

    private void Edited(IPdfDocument document, int page)
    {
        AfterEdit(document, null);
        if (page != CurrentPage && page < document.Pages.Count)
        {
            TurnTo(page);
        }
    }

    private static string? Problem(PdfTextResult result) => result.Status switch
    {
        PdfTextStatus.Success or PdfTextStatus.Unchanged => null,
        PdfTextStatus.Overflow => "chữ quá dài so với chỗ trống",
        PdfTextStatus.MissingGlyph => $"không phông nào có ký tự “{result.Detail}”",
        PdfTextStatus.LegacyFont => "dòng dùng phông mã cũ (TCVN3 hoặc VNI)",
        _ => "trang có nội dung mà phần mềm chưa ghi lại đúng được nên giữ nguyên",
    };

    // ---- Tìm chỗ ----

    /// <summary>Các chỗ có đoạn chữ này. Trang scan được nhận dạng lại từ hình đang thấy nên chữ đã che không còn bị tính.</summary>
    private async Task<List<Spot>> LocateAsync(IPdfDocument document, string text, IReadOnlyList<int> pages, bool named, CancellationToken cancel)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            throw new ToolProblem("Thiếu đoạn chữ cần tìm.");
        }

        text = text.Trim();
        var (spots, scans) = (new List<Spot>(), new List<int>());
        foreach (var page in pages)
        {
            cancel.ThrowIfCancellationRequested();
            var read = await document.ReadTextAsync(page);
            foreach (var match in (await document.FindTextAsync(page, new PdfFind(text))).Where(m => !m.IsHidden))
            {
                var seen = read.Lines.FirstOrDefault(l => l.Id == match.LineId)?.Text ?? text;
                spots.Add(new Spot(page, match.Bounds, document.Pages[page].Width - match.Bounds.X, seen, match.Start, match.Length, false, seen));
            }

            if (IsScan(read) && (named || (await document.FindTextAsync(page, new PdfFind(text, IgnoreAccents: true))).Any(m => m.IsHidden)))
            {
                scans.Add(page);
            }
        }

        if (scans.Count > 0)
        {
            foreach (var (page, lines) in await OcrPages.ReadAsync(document, scans, ocr, OcrLanguage.Vietnamese, null, cancel))
            {
                var real = (await document.ReadTextAsync(page)).Lines;
                var visible = lines.Where(l => l.Turn == 0 && !real.Any(r => r.Contains(l.Bounds.X + l.Bounds.Width / 2, l.Bounds.Y + l.Bounds.Height / 2))).ToList();
                var found = SpotsIn(page, visible, lines, new PdfFind(text), document.Pages[page].Width);
                spots.AddRange(found.Count > 0 ? found : SpotsIn(page, visible, lines, new PdfFind(text, IgnoreAccents: true), document.Pages[page].Width)); // máy hay đọc sai dấu
            }
        }

        return [.. spots.OrderBy(s => s.Page).ThenBy(s => s.Box.Y).ThenBy(s => s.Box.X)];
    }

    private static List<Spot> SpotsIn(int page, IReadOnlyList<OcrLine> lines, IReadOnlyList<OcrLine> all, PdfFind find, double pageWidth)
    {
        var spots = new List<Spot>();
        foreach (var line in lines)
        {
            foreach (var at in find.In(line.Text))
            {
                var (start, words, begin) = (0, new List<OcrWord>(), -1);
                foreach (var word in line.Words)
                {
                    if (start < at + find.Length && start + word.Text.Length > at)
                    {
                        begin = begin < 0 ? start : begin;
                        words.Add(word);
                    }

                    start += word.Text.Length + 1;
                }

                if (words.Count == 0)
                {
                    continue;
                }

                var (left, right) = (words.Min(w => w.Bounds.X), words.Max(w => w.Bounds.Right));
                var size = Math.Max(4, line.Bounds.Height * 0.95);
                var baseline = line.From.Y + (line.To.X > line.From.X ? (line.To.Y - line.From.Y) * ((left + right) / 2 - line.From.X) / (line.To.X - line.From.X) : 0);
                var box = new PdfRect(left, baseline - size * 0.95, right - left, size * LineShare);
                var beside = all.SelectMany(l => l.Words).Select(w => w.Bounds).Where(b => b.X >= right && b.Y < box.Bottom - size * 0.3 && b.Bottom > box.Y + size * 0.3).Select(b => b.X - 2);
                var centered = words.Count == line.Words.Count && all.Any(l => l != line && Math.Abs(l.Bounds.Y - line.Bounds.Y) < 12 * size
                    && Math.Abs(l.Bounds.X + l.Bounds.Width / 2 - (left + right) / 2) < 0.6 * size && Math.Abs(l.Bounds.X - left) > size);
                spots.Add(new Spot(page, box, beside.Append(pageWidth - 14).Min() - left, string.Join(' ', words.Select(w => w.Text)), at - begin, find.Length, true, line.Text, centered));
            }
        }

        return spots;
    }

    private string NotFound(string text, bool named) => $"Không tìm thấy \"{text}\"."
        + (named ? " Đọc lại trang bằng read_page để xem chữ thật sự trên trang, hoặc dùng page_layout rồi cover_area." : " Nếu chữ nằm trong ảnh scan thì gọi lại kèm số trang.");

    // ---- Chữ ----

    private async Task<string> PageLayoutAsync(JsonElement a, CancellationToken cancel)
    {
        var document = Document ?? throw new ToolProblem("Chưa có file PDF nào mở.");
        var page = PageOf(a, document.Pages.Count);
        var size = document.Pages[page];
        var text = await document.ReadTextAsync(page);
        var lines = text.Lines.Select(l => (l.Text, Box: new PdfRect(l.X, l.Y, l.Width, l.Height))).ToList();
        if (IsScan(text))
        {
            lines.AddRange((await OcrPages.ReadAsync(document, [page], ocr, OcrLanguage.Vietnamese, null, cancel))[0].Lines
                .Where(l => !text.Lines.Any(r => r.Contains(l.Bounds.X + l.Bounds.Width / 2, l.Bounds.Y + l.Bounds.Height / 2))).Select(l => (l.Text, l.Bounds)));
        }

        var builder = new StringBuilder(FormattableString.Invariant($"Trang {page + 1}: rộng {size.Width:0}, cao {size.Height:0} điểm{(IsScan(text) ? ", là ảnh scan" : string.Empty)}. Mỗi dòng: x, y, rộng, cao | chữ\n"));
        foreach (var (words, box) in lines.OrderBy(l => l.Box.Y).ThenBy(l => l.Box.X).Take(300))
        {
            builder.Append(FormattableString.Invariant($"{box.X:0}, {box.Y:0}, {box.Width:0}, {box.Height:0} | {words}\n"));
        }

        return builder.ToString();
    }

    /// <summary>Có nhiều chỗ khớp mà chưa nói chỗ nào thì đưa danh sách để AI chọn, chưa hỏi người dùng và chưa sửa gì.</summary>
    private async Task<string?> CheckReplaceAsync(JsonElement a, CancellationToken cancel)
    {
        if (Document is not { } document)
        {
            return "Chưa có file PDF nào mở.";
        }

        var (find, named) = (Str(a, "find").Trim(), Str(a, "pages").Length > 0);
        var spots = await LocateAsync(document, find, PagesOf(a, document.Pages.Count), named, cancel);
        if (spots.Count == 0)
        {
            return NotFound(find, named);
        }

        if (spots.Count == 1 || Flag(a, "all") == true || Whole(a, "nth") is not null)
        {
            return null;
        }

        return $"Chưa sửa gì: có {spots.Count} chỗ khớp. Gọi lại với nth là số của đúng chỗ người dùng nói, hoặc all=true nếu họ muốn thay hết. Thay xong một chỗ thì các chỗ sau đổi số.\n"
            + string.Join("\n", spots.Take(40).Select((s, i) => $"{i + 1}. Trang {s.Page + 1}, {Where(s.Box, document.Pages[s.Page])}: {s.Line}"));
    }

    private static string Where(PdfRect box, PdfPageSize size) =>
        $"cách mép trên {Math.Clamp((box.Y + box.Height / 2) / size.Height, 0, 1):0%}, " + ((box.X + box.Width / 2) / size.Width) switch { < 0.36 => "bên trái", > 0.64 => "bên phải", _ => "ở giữa" };

    private Task<string> ReplaceTextAsync(JsonElement a, CancellationToken cancel) => EditByToolAsync(async document =>
    {
        var (find, by, named) = (Str(a, "find").Trim(), Str(a, "replace").Trim(), Str(a, "pages").Length > 0);
        var spots = await LocateAsync(document, find, PagesOf(a, document.Pages.Count), named, cancel);
        if (spots.Count == 0)
        {
            return NotFound(find, named);
        }

        if (Whole(a, "nth") is { } nth)
        {
            spots = nth >= 1 && nth <= spots.Count ? [spots[nth - 1]] : throw new ToolProblem($"Chỉ có {spots.Count} chỗ khớp.");
        }

        var (done, problems) = (new List<string>(), new List<string>());
        foreach (var spot in spots.Where(s => s.IsPicture))
        {
            cancel.ThrowIfCancellationRequested();
            var result = await RetypeAsync(document, spot, by, a);
            if (Problem(result) is { } why)
            {
                problems.Add($"trang {spot.Page + 1}: {why}");
            }
            else
            {
                done.Add(by.Length == 0 ? $"trang {spot.Page + 1} (đã che \"{spot.Seen}\" trên ảnh scan)" : $"trang {spot.Page + 1} (che \"{spot.Seen}\" trên ảnh scan rồi gõ đè)");
            }
        }

        // Chữ thật: sửa theo dòng, làm từ cuối dòng lên để vị trí phía trước không đổi.
        foreach (var group in spots.Where(s => !s.IsPicture).GroupBy(s => s.Page))
        {
            var query = new PdfFind(find);
            var change = new PdfTextChange(Color: ColorOf(a));
            var result = await document.RewriteTextAsync([group.Key], null, (_, line) =>
            {
                var hits = query.In(line.Text).Where(at => group.Any(s => s.At == at && s.Seen == line.Text && line.Contains(s.Box.X + s.Box.Width / 2, s.Box.Y + s.Box.Height / 2))).Reverse().ToList();
                var text = hits.Aggregate(line.Text, (now, at) => query.Replace(now, SameCase(line.Text.Substring(at, query.Length), find, by), at));
                return hits.Count == 0 ? null : new PdfTextRewrite(text, change);
            }, PdfTextFit.Shrink);
            if (result.Changed > 0)
            {
                done.Add($"trang {group.Key + 1} ({result.Changed} dòng)");
            }

            if (result.Failed > 0)
            {
                problems.Add($"trang {group.Key + 1}: {Problem(new PdfTextResult(result.Problem ?? PdfTextStatus.Unsafe, result.Detail))}");
            }
        }

        if (done.Count > 0)
        {
            Edited(document, spots[0].Page);
        }

        return (done.Count > 0 ? "Đã làm: " + string.Join("; ", done) + ". Chưa lưu; nhắc người dùng xem lại trang rồi bấm Lưu. " : "Chưa thay được chỗ nào. ")
            + (problems.Count > 0 ? "Không làm được: " + string.Join("; ", problems) + "." : string.Empty);
    });

    // Trên trang ghi HOA hết thì chữ mới cũng ghi HOA.
    private static string SameCase(string old, string find, string by) =>
        old.Any(char.IsLetter) && old == old.ToUpper(Vietnamese) && find != find.ToUpper(Vietnamese) ? by.ToUpper(Vietnamese) : by;

    /// <summary>Che chữ trong ảnh scan rồi gõ chữ mới cùng chân chữ, cùng cỡ; dài quá chỗ trống thì thu nhỏ.</summary>
    private async Task<PdfTextResult> RetypeAsync(IPdfDocument document, Spot spot, string by, JsonElement a) =>
        (await document.CoverAsync([await PlanCoverAsync(document, spot, by, a)]))[0];

    private async Task<PdfCover> PlanCoverAsync(IPdfDocument document, Spot spot, string by, JsonElement a)
    {
        // Dấu câu dính vào chữ cũ thì phải gõ lại, vì che là che cả từ.
        var end = Math.Min(spot.Seen.Length, spot.At + spot.Length);
        var text = spot.Seen[..spot.At] + SameCase(spot.Seen[spot.At..end], Str(a, "find").Trim(), by) + spot.Seen[end..];
        var style = StyleOf(a, spot.Size);
        if (Num(a, "size") is null)
        {
            style = Str(a, "font").Length > 0 ? style : style with { Family = await LooksLikeAsync(document, spot, style) };
            var (thin, thick) = (await FitAsync(document, spot, style with { Bold = false }), await FitAsync(document, spot, style with { Bold = true }));
            style = Flag(a, "bold") ?? await LooksBoldAsync(document, spot, thin, thick) ? thick : thin;
        }

        var width = await MeasureAsync(document, spot.Page, text, style);
        var centered = Str(a, "align") is { Length: > 0 } align ? align == "center" : spot.Centered;
        var room = centered ? 2 * Math.Min(spot.Box.X + spot.Box.Width / 2 - 14, spot.Room - spot.Box.Width / 2) : spot.Room;
        if (width > room && room > 0)
        {
            var shrink = Math.Max(0.5, room / width);
            (style, width) = (style with { Size = style.Size * shrink }, width * shrink);
        }

        style = style with { Size = Math.Round(style.Size, 1) };
        var x = centered && width > 0 ? spot.Box.X + (spot.Box.Width - width) / 2 : spot.Box.X;
        var area = new PdfRect(spot.Box.X - 1, spot.Box.Y, spot.Box.Width + 2, spot.Box.Height).FitInside(document.Pages[spot.Page]);
        return new PdfCover(spot.Page, area, x, spot.Baseline, text, style);
    }

    /// <summary>Phông giống chữ trong hình nhất: gõ thử chữ cũ bằng từng phông rồi so với hình. Không chắc thì giữ phông đang chọn.</summary>
    private async Task<string> LooksLikeAsync(IPdfDocument document, Spot spot, PdfTextStyle style)
    {
        const double dpi = 200;
        var (size, box) = (document.Pages[spot.Page], spot.Box.FitInside(document.Pages[spot.Page]));
        var picture = await document.CaptureAsync(spot.Page, box, dpi);
        var seen = Gray(picture.Pixels);
        var (best, family) = (0.0, style.Family);
        foreach (var name in new[] { style.Family, "Times New Roman", "Arial" }.Distinct().Where(n => engine.FontFamilies.Contains(n)))
        {
            foreach (var bold in new[] { false, true })
            {
                var typed = await FitAsync(document, spot, style with { Family = name, Bold = bold });
                if (await document.PreviewTextAsync(spot.Page, new PdfTextPlace([], spot.Box.X, spot.Baseline, typed, box), spot.Seen, [], (int)(size.Width / 72 * dpi)) is { } drawn
                    && Likeness(seen, picture.Width, picture.Height, drawn, (int)Math.Round(box.X / size.Width * drawn.PixelWidth), (int)Math.Round((box.Y / size.Height - drawn.Top) / drawn.Height * drawn.PixelHeight)) is var alike && alike > best)
                {
                    (best, family) = (alike, name);
                }
            }
        }

        return family;
    }

    private static byte[] Gray(byte[] pixels) => [.. Enumerable.Range(0, pixels.Length / 4).Select(i => pixels[i * 4 + 3] == 0 ? (byte)255 : (byte)((pixels[i * 4] + pixels[i * 4 + 1] * 2 + pixels[i * 4 + 2]) / 4))];

    /// <summary>Hai hình giống nhau tới đâu (tương quan, 1 là y hệt), cho lệch nhau vài điểm ảnh.</summary>
    private static double Likeness(byte[] seen, int width, int height, PdfTextPreview drawn, int left, int top)
    {
        var (typed, best) = (Gray(drawn.Pixels), 0.0);
        for (var dy = -4; dy <= 4; dy++)
        {
            for (var dx = -4; dx <= 4; dx++)
            {
                double n = 0, a = 0, b = 0, aa = 0, bb = 0, ab = 0;
                for (var y = 0; y < height; y++)
                {
                    for (var x = 0; x < width; x++)
                    {
                        var (column, row) = (left + x + dx, top + y + dy);
                        double p = seen[y * width + x], q = column >= 0 && row >= 0 && column < drawn.PixelWidth && row < drawn.PixelHeight ? typed[row * drawn.PixelWidth + column] : 255;
                        (n, a, b, aa, bb, ab) = (n + 1, a + p, b + q, aa + p * p, bb + q * q, ab + p * q);
                    }
                }

                var spread = Math.Sqrt((aa - a * a / n) * (bb - b * b / n));
                best = spread > 0 ? Math.Max(best, (ab - a * b / n) / spread) : best;
            }
        }

        return best;
    }

    /// <summary>Cỡ chữ để chữ cũ rộng đúng như trên hình: bề ngang cho biết cỡ đúng hơn chiều cao.</summary>
    private static async Task<PdfTextStyle> FitAsync(IPdfDocument document, Spot spot, PdfTextStyle style) =>
        await MeasureAsync(document, spot.Page, spot.Seen, style) is > 0 and var old ? style with { Size = Math.Clamp(spot.Size * spot.Box.Width / old, spot.Size * 0.75, spot.Size * 1.2) } : style;

    /// <summary>Chữ trong hình có đậm không: so lượng mực của nó với khi gõ thường và gõ đậm.</summary>
    private static async Task<bool> LooksBoldAsync(IPdfDocument document, Spot spot, PdfTextStyle thin, PdfTextStyle thick)
    {
        var box = spot.Box.FitInside(document.Pages[spot.Page]);
        var size = document.Pages[spot.Page];
        var picture = await document.CaptureAsync(spot.Page, box, 200);
        var ink = Ink(picture.Pixels, picture.Width, 0, picture.Width, 0, picture.Height);
        var (light, heavy) = (await TypedAsync(thin), await TypedAsync(thick));
        return ink > 0 && light > 0 && heavy > light && ink > light + 0.65 * (heavy - light);

        // Gõ thử chữ cũ đè lên chính nó, chỉ để xem, file không đổi.
        async Task<double> TypedAsync(PdfTextStyle style)
        {
            var place = new PdfTextPlace([], spot.Box.X, spot.Baseline, style, box);
            if (await document.PreviewTextAsync(spot.Page, place, spot.Seen, [], (int)(size.Width / 72 * 200)) is not { } drawn)
            {
                return 0;
            }

            double Row(double y) => (y / size.Height - drawn.Top) / drawn.Height * drawn.PixelHeight;
            double Column(double x) => x / size.Width * drawn.PixelWidth;
            return Ink(drawn.Pixels, drawn.PixelWidth, (int)Math.Max(0, Column(box.X)), (int)Math.Min(drawn.PixelWidth, Column(box.Right)), (int)Math.Max(0, Row(box.Y)), (int)Math.Min(drawn.PixelHeight, Row(box.Bottom)));
        }
    }

    /// <summary>Phần diện tích có mực, so chỗ đậm nhất với màu giấy; 0 là hình quá mờ.</summary>
    private static double Ink(byte[] pixels, int stride, int left, int right, int top, int bottom)
    {
        var tones = new List<int>();
        for (var y = top; y < bottom; y++)
        {
            for (var i = (y * stride + left) * 4; i < (y * stride + right) * 4; i += 4)
            {
                if (pixels[i + 3] > 0)
                {
                    tones.Add((pixels[i] + pixels[i + 1] * 2 + pixels[i + 2]) / 4);
                }
            }
        }

        if (tones.Count == 0)
        {
            return 0;
        }

        tones.Sort();
        var (dark, paper) = (tones[tones.Count / 50], tones[tones.Count * 3 / 4]);
        return paper - dark < 50 ? 0 : tones.Where(t => paper - t > 0.12 * (paper - dark)).Sum(t => Math.Min(1.0, (double)(paper - t) / (paper - dark))) / tones.Count; // bỏ qua hạt nhiễu của giấy
    }

    /// <summary>Bề ngang của chữ khi gõ bằng kiểu này; 0 là không đo được.</summary>
    private static async Task<double> MeasureAsync(IPdfDocument document, int page, string text, PdfTextStyle style)
    {
        const double small = 4; // đo ở cỡ nhỏ để chữ dài cũng nằm trên một dòng
        if (string.IsNullOrWhiteSpace(text))
        {
            return 0;
        }

        var place = new PdfTextPlace([], 20, document.Pages[page].Height / 2, style with { Size = small });
        return await document.PreviewTextAsync(page, place, text, [], 200) is { Carets: { Count: > 1 } carets } && carets[^1].Line == carets[0].Line
            ? (carets[^1].X - carets[0].X) * style.Size / small : 0;
    }

    private Task<string> CoverAreaAsync(JsonElement a, CancellationToken cancel) => EditByToolAsync(async document =>
    {
        var page = PageOf(a, document.Pages.Count);
        var size = document.Pages[page];
        if ((Num(a, "x"), Num(a, "y"), Num(a, "width"), Num(a, "height")) is not ({ } x, { } y, > 0 and var width, > 0 and var height) || x < 0 || y < 0 || x >= size.Width || y >= size.Height)
        {
            throw new ToolProblem(FormattableString.Invariant($"Vùng cần che nằm ngoài trang. Trang rộng {size.Width:0}, cao {size.Height:0}."));
        }

        var area = new PdfRect(x, y, Math.Min(width, size.Width - x), Math.Min(height, size.Height - y));
        var style = StyleOf(a, Math.Min(area.Height * 0.8, 72));
        if (Problem(await document.CoverAsync(page, area, x + 1, y + area.Height / 2 + style.Size * 0.35, Str(a, "text"), style, PdfTextFit.Shrink)) is { } why)
        {
            throw new ToolProblem("Không che được: " + why + ".");
        }

        Edited(document, page);
        return "Đã che vùng đó" + (Str(a, "text").Length > 0 ? " và gõ chữ mới" : string.Empty) + ". Chưa lưu. Nội dung cũ chỉ bị che, vẫn còn trong file.";
    });

    private Task<string> AddTextToolAsync(JsonElement a, CancellationToken cancel) => EditByToolAsync(async document =>
    {
        var page = PageOf(a, document.Pages.Count);
        var text = Str(a, "text");
        var spot = Str(a, "near") is { Length: > 0 } near ? (await LocateAsync(document, near, [page], true, cancel)).FirstOrDefault() ?? throw new ToolProblem(NotFound(near, true)) : null;
        var style = StyleOf(a, spot?.Size ?? _newTextStyle.Size);
        var (x, baseline) = spot is null
            ? (Num(a, "x") ?? throw new ToolProblem("Cần x và y, hoặc near."), (Num(a, "y") ?? throw new ToolProblem("Cần x và y, hoặc near.")) + style.Size * 0.95)
            : Str(a, "side") switch
            {
                "below" => (spot.Box.X, spot.Baseline + style.Size * LineShare),
                "above" => (spot.Box.X, spot.Baseline - spot.Size * LineShare),
                _ => (spot.Box.Right + style.Size * 0.3, spot.Baseline),
            };
        if (x < 0 || x >= document.Pages[page].Width || baseline <= 0 || baseline > document.Pages[page].Height)
        {
            throw new ToolProblem("Chỗ đặt chữ nằm ngoài trang.");
        }

        var result = await document.AddTextAsync(page, x, baseline, text, style, PdfTextFit.Wrap);
        if (Problem(result) is { } why || result.Status == PdfTextStatus.Unchanged)
        {
            throw new ToolProblem("Không thêm được chữ: " + (Problem(result) ?? "chữ rỗng") + ".");
        }

        Edited(document, page);
        return $"Đã thêm chữ vào trang {page + 1}. Chưa lưu.";
    });

    private Task<string> FormatTextAsync(JsonElement a, CancellationToken cancel) => EditByToolAsync(async document =>
    {
        var query = new PdfFind(Str(a, "find").Trim());
        var font = Str(a, "font").Length > 0 ? StyleOf(a, 12).Family : null;
        var change = new PdfTextChange(font, Num(a, "size") is { } size ? Math.Clamp(size, 1, 500) : null, Flag(a, "bold"), Flag(a, "italic"), ColorOf(a));
        if (query.Text.Length == 0 || change == PdfTextChange.None)
        {
            throw new ToolProblem("Cần đoạn chữ và ít nhất một thứ cần đổi.");
        }

        var first = -1;
        var result = await document.RewriteTextAsync(PagesOf(a, document.Pages.Count), null, (page, line) =>
        {
            if (!query.In(line.Text).Any())
            {
                return null;
            }

            first = first < 0 ? page : first;
            return new PdfTextRewrite(line.Text, change);
        }, PdfTextFit.Shrink);
        if (result.Changed > 0)
        {
            Edited(document, Math.Max(0, first));
        }

        return result.Changed + result.Failed == 0 ? $"Không có dòng chữ thật nào chứa \"{query.Text}\" (chữ trong ảnh scan thì không đổi kiểu được)."
            : $"Đã đổi {result.Changed} dòng." + (result.Failed > 0 ? $" {result.Failed} dòng không đổi được: {Problem(new PdfTextResult(result.Problem ?? PdfTextStatus.Unsafe, result.Detail))}." : string.Empty) + " Chưa lưu.";
    });

    private Task<string> MarkTextAsync(JsonElement a, CancellationToken cancel) => EditByToolAsync(async document =>
    {
        var (find, named, style) = (Str(a, "find"), Str(a, "pages").Length > 0, Str(a, "style"));
        var spots = await LocateAsync(document, find, PagesOf(a, document.Pages.Count), named, cancel);
        if (spots.Count == 0)
        {
            return NotFound(find, named);
        }

        var color = ColorOf(a);
        PdfShape Mark(PdfRect box) => style switch
        {
            "underline" => LineAt(box, UnderlineAt(box), color ?? 0xFF0000),
            "strike" => LineAt(box, StrikeAt(box), color ?? 0xFF0000),
            _ => PdfShape.Box(PdfShapeKind.Rectangle, box) with { Stroke = null, Fill = color ?? 0xFFFF00, Multiply = true },
        };

        var (done, skipped) = (0, new List<int>());
        foreach (var group in spots.GroupBy(s => s.Page))
        {
            if (await document.AddShapesAsync(group.Key, [.. group.Select(s => Mark(s.Box))]))
            {
                done += group.Count();
            }
            else
            {
                skipped.Add(group.Key + 1);
            }
        }

        if (done > 0)
        {
            Edited(document, spots[0].Page);
        }

        return $"Đã đánh dấu {done} chỗ." + (skipped.Count > 0 ? $" Trang {string.Join(", ", skipped)} được giữ nguyên vì chưa ghi lại đúng được." : string.Empty) + " Chưa lưu.";
    });

    private Task<string> AddNoteToolAsync(JsonElement a, CancellationToken cancel) => EditByToolAsync(async document =>
    {
        var page = PageOf(a, document.Pages.Count);
        if (Str(a, "text").Trim() is not { Length: > 0 } text)
        {
            throw new ToolProblem("Thiếu nội dung ghi chú.");
        }

        var spot = Str(a, "near") is { Length: > 0 } near ? (await LocateAsync(document, near, [page], true, cancel)).FirstOrDefault() ?? throw new ToolProblem(NotFound(near, true)) : null;
        var size = document.Pages[page];
        await document.AddNoteAsync(page, Math.Clamp(spot?.Box.Right + 4 ?? Num(a, "x") ?? 36, 0, size.Width - 24), Math.Clamp(spot?.Box.Y ?? Num(a, "y") ?? 36, 0, size.Height - 24), text);
        Edited(document, page);
        return $"Đã thêm ghi chú vào trang {page + 1}. Chưa lưu.";
    });

    // ---- Trang ----

    private Task<string> RotatePagesToolAsync(JsonElement a, CancellationToken cancel) => EditByToolAsync(async document =>
    {
        var pages = NeededPages(a, document.Pages.Count);
        if (Whole(a, "degrees") is not { } degrees || degrees % 90 != 0 || degrees % 360 == 0)
        {
            throw new ToolProblem("Góc xoay phải là 90, 180, 270 hoặc -90.");
        }

        await document.RotatePagesAsync(pages, degrees / 90 % 4);
        Edited(document, pages[0]);
        return $"Đã xoay {pages.Count} trang. Chưa lưu.";
    });

    private Task<string> DeletePagesToolAsync(JsonElement a, CancellationToken cancel) => EditByToolAsync(async document =>
    {
        var pages = NeededPages(a, document.Pages.Count);
        if (pages.Count >= document.Pages.Count)
        {
            throw new ToolProblem("Không xoá được: file phải còn ít nhất một trang.");
        }

        await document.DeletePagesAsync(pages);
        AfterEdit(document, [Math.Min(pages[0], document.Pages.Count - 1)]);
        return $"Đã xoá {pages.Count} trang, còn {document.Pages.Count} trang. Số trang phía sau đã đổi. Hoàn tác được; chưa lưu.";
    });

    private Task<string> MovePagesToolAsync(JsonElement a, CancellationToken cancel) => EditByToolAsync(async document =>
    {
        var pages = NeededPages(a, document.Pages.Count);
        if (Whole(a, "before") is not { } before || before < 1 || before > document.Pages.Count + 1)
        {
            throw new ToolProblem($"Chỗ đặt phải từ 1 đến {document.Pages.Count + 1}.");
        }

        await document.MovePagesAsync(pages, before - 1);
        var first = before - 1 - pages.Count(p => p < before - 1);
        AfterEdit(document, [.. Enumerable.Range(first, pages.Count)]);
        return $"Đã chuyển, các trang đó giờ bắt đầu từ trang {first + 1}. Chưa lưu.";
    });

    private Task<string> DuplicatePagesToolAsync(JsonElement a, CancellationToken cancel) => EditByToolAsync(async document =>
    {
        var pages = NeededPages(a, document.Pages.Count);
        await document.DuplicatePagesAsync(pages, pages[^1] + 1);
        AfterEdit(document, [.. Enumerable.Range(pages[^1] + 1, pages.Count)]);
        return $"Đã nhân đôi, bản sao bắt đầu từ trang {pages[^1] + 2}. Chưa lưu.";
    });

    private Task<string> InsertBlankToolAsync(JsonElement a, CancellationToken cancel) => EditByToolAsync(async document =>
    {
        if (Whole(a, "after") is not { } after || after < 0 || after > document.Pages.Count)
        {
            throw new ToolProblem($"Số trang phải từ 0 đến {document.Pages.Count}.");
        }

        await document.InsertBlankPageAsync(after, document.Pages[Math.Max(0, after - 1)]);
        AfterEdit(document, [after]);
        return $"Đã thêm trang trắng, là trang {after + 1}. Chưa lưu.";
    });

    private Task<string> MarkByToolAsync(PdfMarkKind kind, IReadOnlyList<int>? pages, Func<int, PdfPageSize, PdfPageMark?> create) => EditByToolAsync(async document =>
    {
        var result = await document.MarkPagesAsync(kind, pages ?? [.. Enumerable.Range(0, document.Pages.Count)], create);
        if (result.MissingGlyph is { } glyph)
        {
            throw new ToolProblem($"Không phông nào có ký tự “{glyph}”.");
        }

        if (result.Changed > 0)
        {
            AfterEdit(document, null);
        }

        return (result.Changed > 0 ? $"Đã làm trên {result.Changed} trang. Chưa lưu." : "Không trang nào đổi (chỉ bỏ được nội dung do phần mềm này đặt).")
            + (result.Skipped > 0 ? $" Bỏ qua {result.Skipped} trang vì chưa ghi lại đúng được." : string.Empty);
    });

    private int PageCount => Document?.Pages.Count ?? throw new ToolProblem("Chưa có file PDF nào mở.");

    private Task<string> PageNumbersToolAsync(JsonElement a, CancellationToken cancel)
    {
        if (Flag(a, "remove") == true)
        {
            return MarkByToolAsync(PdfMarkKind.PageNumber, null, (_, _) => null);
        }

        var (place, format, start, skip) = (Str(a, "place"), Str(a, "format") is { Length: > 0 } f ? f : "{n}", Math.Max(0, Whole(a, "start") ?? 1), Flag(a, "skip_first") == true);
        if (!format.Contains("{n}", StringComparison.Ordinal))
        {
            throw new ToolProblem("Mẫu số trang phải có {n}.");
        }

        var side = place.EndsWith("left", StringComparison.Ordinal) ? PdfSide.Left : place.EndsWith("right", StringComparison.Ordinal) ? PdfSide.Right : PdfSide.Center;
        var (level, last) = (place.StartsWith("top", StringComparison.Ordinal) ? PdfLevel.Top : PdfLevel.Bottom, start + PageCount - 1);
        var style = _newTextStyle with { Size = 11, Bold = false, Italic = false, Color = 0 };
        return MarkByToolAsync(PdfMarkKind.PageNumber, null, (i, _) => i == 0 && skip ? null
            : new PdfPageMark([new PdfStamp(format.Replace("{n}", $"{start + i}").Replace("{N}", $"{last}"), style, side, level)], []));
    }

    private Task<string> HeaderFooterToolAsync(JsonElement a, CancellationToken cancel)
    {
        if (Flag(a, "remove") == true)
        {
            return MarkByToolAsync(PdfMarkKind.HeaderFooter, null, (_, _) => null);
        }

        var (header, footer) = (Str(a, "header").Trim(), Str(a, "footer").Trim());
        if (header.Length + footer.Length == 0)
        {
            throw new ToolProblem("Cần chữ đầu trang hoặc chân trang.");
        }

        var side = Str(a, "align") switch { "center" => PdfSide.Center, "right" => PdfSide.Right, _ => PdfSide.Left };
        var style = _newTextStyle with { Size = 10, Bold = false, Italic = false, Color = 0x404040 };
        var mark = new PdfPageMark([new PdfStamp(header, style, side, PdfLevel.Top), new PdfStamp(footer, style, side, PdfLevel.Bottom)], []);
        return MarkByToolAsync(PdfMarkKind.HeaderFooter, PagesOf(a, PageCount), (_, _) => mark);
    }

    private Task<string> WatermarkToolAsync(JsonElement a, CancellationToken cancel)
    {
        if (Flag(a, "remove") == true)
        {
            return MarkByToolAsync(PdfMarkKind.Watermark, null, (_, _) => null);
        }

        if (Str(a, "text").Trim() is not { Length: > 0 } text)
        {
            throw new ToolProblem("Thiếu chữ mờ.");
        }

        var stamp = new PdfStamp(text, new PdfTextStyle("Arial", 110, true, false, ColorOf(a) ?? 0x808080), PdfSide.Center, PdfLevel.Middle) { Angle = 45, Opacity = 0.15, Margin = 40 };
        return MarkByToolAsync(PdfMarkKind.Watermark, PagesOf(a, PageCount), (_, _) => new PdfPageMark([stamp], []));
    }

    // ---- Hoàn tác, lưu, mở chức năng ----

    private Task<string> UndoToolAsync(JsonElement a, CancellationToken cancel) => EditByToolAsync(async document =>
    {
        var done = 0;
        for (var steps = Math.Clamp(Whole(a, "steps") ?? 1, 1, 50); done < steps && document.CanUndo; done++)
        {
            await document.UndoAsync();
        }

        if (done == 0)
        {
            return "Không còn bước nào để hoàn tác.";
        }

        _placed = null;
        AfterEdit(document, null);
        return $"Đã hoàn tác {done} bước.";
    });

    private async Task<string> SaveToolAsync(JsonElement a, CancellationToken cancel)
    {
        if (Document is null)
        {
            throw new ToolProblem("Chưa có file PDF nào mở.");
        }

        if (!HasUnsavedChanges)
        {
            return "File không có thay đổi nào chưa lưu.";
        }

        var saved = false;
        if (await CommitTextAsync() && await CanSaveAsync())
        {
            await RunBusyAsync(async () => saved = await SaveCoreAsync(), "Không lưu được");
        }

        return saved ? $"Đã lưu: {CurrentPath}" : "Chưa lưu: người dùng thôi không lưu, hoặc không ghi được file.";
    }

    /// <summary>Các chức năng mở ra cho người dùng làm tiếp. Edits là cần quyền sửa file.</summary>
    private static readonly Dictionary<string, (string Name, bool Edits, Action<EditorPageViewModel> Open)> ToolDoors = new()
    {
        ["merge"] = ("Ghép file", true, e => e.MergeCommand.Execute(null)),
        ["split"] = ("Tách file", false, e => e.StartOrganizeCommand.Execute(OrganizeMode.Split)),
        ["word"] = ("Chuyển sang Word", false, e => e.StartOrganizeCommand.Execute(OrganizeMode.Word)),
        ["compress"] = ("Nén file", false, e => e.CompressCommand.Execute(null)),
        ["protect"] = ("Đặt mật khẩu", false, e => e.ProtectCommand.Execute(null)),
        ["print"] = ("In", false, e => e.PrintCommand.Execute(null)),
        ["export_images"] = ("Xuất ra ảnh", false, e => e.ExportImagesCommand.Execute(null)),
        ["save_as"] = ("Lưu thành file khác", false, e => e.SaveAsCommand.Execute(null)),
        ["picture"] = ("Chèn hình", true, e => e.InsertPictureCommand.Execute(null)),
        ["table"] = ("Chèn bảng", true, e => e.InsertTableCommand.Execute(null)),
        ["border"] = ("Viền trang", true, e => e.PageBorderCommand.Execute(null)),
        ["signature"] = ("Lấy chữ ký, con dấu", true, e => e.Use(EditorTool.Signature)),
        ["cover"] = ("Che và gõ đè", true, e => e.Use(EditorTool.Cover)),
        ["pen"] = ("Bút vẽ", true, e => e.Use(EditorTool.Pen)),
    };

    private void Use(EditorTool tool)
    {
        if (Tool != tool)
        {
            ChooseToolCommand.Execute(tool); // bấm lại công cụ đang dùng thì tắt nó
        }
    }

    private Task<string> OpenToolAsync(JsonElement a, CancellationToken cancel)
    {
        if (!ToolDoors.TryGetValue(Str(a, "name"), out var door))
        {
            throw new ToolProblem("Không có chức năng đó. Chọn một trong: " + string.Join(", ", ToolDoors.Keys));
        }

        if (Document is null || IsBusy || (door.Edits && !CanEdit))
        {
            throw new ToolProblem(Document is null ? "Chưa có file PDF nào mở." : IsBusy ? "Phần mềm đang bận việc khác." : "Chưa sửa được: " + ViewOnlyText);
        }

        door.Open(this);
        return Task.FromResult($"Đã mở \"{door.Name}\" trên màn hình. Việc chưa làm xong: nhờ người dùng làm tiếp ở đó.");
    }
}
