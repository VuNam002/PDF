using PdfTricc.Application.Common.Interfaces;
using PdfTricc.Application.Common.Models;
using PdfTricc.Features.Editor.Services;
using PdfTricc.Features.Editor.Views;
using PdfTricc.UI.Controls;

namespace PdfTricc.Features.Editor.Pages;

/// <summary>Số trang, đầu/chân trang, hình mờ, viền; trang trắng, nhân đôi, tách; xuất ảnh, chữ, Word; thông tin file.</summary>
public sealed partial class EditorPageViewModel
{
    private static readonly string[] Places = ["Dưới, ở giữa", "Dưới, bên phải", "Dưới, bên trái", "Trên, ở giữa", "Trên, bên phải", "Trên, bên trái"];
    private static readonly string[] Numbers = ["1", "1/9", "Trang 1", "Trang 1/9", "- 1 -"];

    private static (PdfSide, PdfLevel) PlaceAt(int index) =>
        ((index % 3) switch { 0 => PdfSide.Center, 1 => PdfSide.Right, _ => PdfSide.Left }, index < 3 ? PdfLevel.Bottom : PdfLevel.Top);

    private static Input PagesInput() => PdfExporter.PagesInput();

    private IReadOnlyList<int>? ReadPages(string? text) => exporter.ReadPages(text, Document?.Pages.Count ?? 0);

    private async Task<bool> CanStartAsync() => CanEdit && !IsBusy && await CommitTextAsync();

    private Task MarkAsync(PdfMarkKind kind, IReadOnlyList<int> pages, Func<int, PdfPageSize, PdfPageMark?> create, string done) => RunBusyAsync(async () =>
    {
        if (Document is not { } document)
        {
            return;
        }

        var result = await document.MarkPagesAsync(kind, pages, create);
        if (result.MissingGlyph is { } glyph)
        {
            Toast.Error("Có ký tự không dùng được", $"Không font nào có ký tự “{glyph}”.");
            return;
        }

        if (result.Changed > 0)
        {
            AfterEdit(document, null);
        }

        if (result.Skipped > 0)
        {
            Toast.Warning($"Đã bỏ qua {result.Skipped} trang", "Các trang này có nội dung mà phần mềm chưa ghi lại đúng được nên được giữ nguyên.");
        }
        else if (result.Changed > 0)
        {
            Toast.Success(done, $"{result.Changed} trang. Bấm Ctrl+Z để bỏ.");
        }
        else
        {
            Toast.Info("Không có gì để bỏ", "Chỉ bỏ được nội dung do phần mềm này đặt.");
        }
    }, "Không đặt được");

    private Task UnmarkAsync(PdfMarkKind kind, string done) =>
        MarkAsync(kind, [.. Enumerable.Range(0, Document?.Pages.Count ?? 0)], (_, _) => null, done);

    [RelayCommand]
    private async Task PageNumbersAsync()
    {
        if (!await CanStartAsync() || Document is not { } document)
        {
            return;
        }

        var (place, format, start, first) = (FormDialog.Choice(0, Places), FormDialog.Choice(0, Numbers), new Input { Text = "1", Keyboard = Keyboard.Numeric }, new ShadCheckbox { Text = "Không đánh số ở trang đầu" });
        var answer = await FormDialog.ShowAsync("Số trang", "Số trang đã đặt trước đó sẽ được thay.", "Đặt số trang", "Bỏ số trang", ("Vị trí", place), ("Kiểu", format), ("Bắt đầu từ số", start), (string.Empty, first));
        if (answer == FormAnswer.Remove)
        {
            await UnmarkAsync(PdfMarkKind.PageNumber, "Đã bỏ số trang");
        }

        if (answer != FormAnswer.Accept)
        {
            return;
        }

        if (!int.TryParse(start.Text, out var from) || from is < 0 or > 1_000_000)
        {
            Toast.Warning("Số bắt đầu chưa đúng", "Nhập một số từ 0 trở lên.");
            return;
        }

        var count = document.Pages.Count;
        var style = _newTextStyle with { Size = 11, Bold = false, Italic = false, Color = 0 };
        var (side, level) = PlaceAt(place.SelectedIndex);
        var last = from + count - 1;
        await MarkAsync(PdfMarkKind.PageNumber, [.. Enumerable.Range(0, count)], (i, _) => i == 0 && first.IsChecked ? null
            : new PdfPageMark([new PdfStamp(Numbers[format.SelectedIndex].Replace("1", "{n}").Replace("9", "{N}").Replace("{n}", $"{from + i}").Replace("{N}", $"{last}"), style, side, level)], []), "Đã đặt số trang");
    }

    [RelayCommand]
    private async Task HeaderFooterAsync()
    {
        if (!await CanStartAsync())
        {
            return;
        }

        var (header, headerSide, footer, footerSide, pagesText) = (new Input { Placeholder = "Ví dụ: Công ty ABC" }, FormDialog.Choice(0, "Bên trái", "Ở giữa", "Bên phải"), new Input { Placeholder = "Ví dụ: Tài liệu nội bộ" }, FormDialog.Choice(0, "Bên trái", "Ở giữa", "Bên phải"), PagesInput());
        var answer = await FormDialog.ShowAsync("Đầu trang và chân trang", "Đầu trang, chân trang đã đặt trước đó sẽ được thay.", "Đặt", "Bỏ đầu/chân trang",
            ("Đầu trang", header), (string.Empty, headerSide), ("Chân trang", footer), (string.Empty, footerSide), ("Áp dụng cho trang", pagesText));
        if (answer == FormAnswer.Remove)
        {
            await UnmarkAsync(PdfMarkKind.HeaderFooter, "Đã bỏ đầu trang, chân trang");
        }

        if (answer != FormAnswer.Accept || (string.IsNullOrWhiteSpace(header.Text) && string.IsNullOrWhiteSpace(footer.Text)) || ReadPages(pagesText.Text) is not { } pages)
        {
            return;
        }

        var style = _newTextStyle with { Size = 10, Bold = false, Italic = false, Color = 0x404040 };
        var mark = new PdfPageMark([new PdfStamp(header.Text?.Trim() ?? string.Empty, style, (PdfSide)headerSide.SelectedIndex, PdfLevel.Top), new PdfStamp(footer.Text?.Trim() ?? string.Empty, style, (PdfSide)footerSide.SelectedIndex, PdfLevel.Bottom)], []);
        await MarkAsync(PdfMarkKind.HeaderFooter, pages, (_, _) => mark, "Đã đặt đầu trang, chân trang");
    }

    [RelayCommand]
    private async Task WatermarkAsync()
    {
        if (!await CanStartAsync())
        {
            return;
        }

        int[] colors = [0x808080, 0xFF0000, 0x0070C0];
        double[] strengths = [0.15, 0.3, 0.5];
        var (text, color, strength, flat, pagesText) = (new Input { Text = "BẢN NHÁP" }, FormDialog.Choice(0, "Xám", "Đỏ", "Xanh"), FormDialog.Choice(0, "Nhạt", "Vừa", "Đậm"), new ShadCheckbox { Text = "Nằm ngang thay vì chéo" }, PagesInput());
        var answer = await FormDialog.ShowAsync("Hình mờ", "Chữ mờ lớn nằm trên nội dung, nhìn xuyên qua được.", "Đặt hình mờ", "Bỏ hình mờ", ("Chữ", text), ("Màu", color), ("Độ đậm", strength), (string.Empty, flat), ("Áp dụng cho trang", pagesText));
        if (answer == FormAnswer.Remove)
        {
            await UnmarkAsync(PdfMarkKind.Watermark, "Đã bỏ hình mờ");
        }

        if (answer != FormAnswer.Accept || string.IsNullOrWhiteSpace(text.Text) || ReadPages(pagesText.Text) is not { } pages)
        {
            return;
        }

        var stamp = new PdfStamp(text.Text.Trim(), new PdfTextStyle("Arial", 110, true, false, colors[color.SelectedIndex]), PdfSide.Center, PdfLevel.Middle) { Angle = flat.IsChecked ? 0 : 45, Opacity = strengths[strength.SelectedIndex], Margin = 40 };
        await MarkAsync(PdfMarkKind.Watermark, pages, (_, _) => new PdfPageMark([stamp], []), "Đã đặt hình mờ");
    }

    [RelayCommand]
    private async Task PageBorderAsync()
    {
        if (!await CanStartAsync())
        {
            return;
        }

        double[] widths = [0.5, 1, 2, 4];
        double[] margins = [14, 28, 42];
        int[] colors = [0x000000, 0x808080, 0xC00000, 0x0070C0];
        var (width, margin, color, twice, pagesText) = (FormDialog.Choice(1, "Mảnh", "Vừa", "Dày", "Rất dày"), FormDialog.Choice(0, "0,5 cm", "1 cm", "1,5 cm"), FormDialog.Choice(0, "Đen", "Xám", "Đỏ", "Xanh"), new ShadCheckbox { Text = "Viền đôi" }, PagesInput());
        var answer = await FormDialog.ShowAsync("Viền trang", null, "Đặt viền", "Bỏ viền", ("Nét", width), ("Cách mép giấy", margin), ("Màu", color), (string.Empty, twice), ("Áp dụng cho trang", pagesText));
        if (answer == FormAnswer.Remove)
        {
            await UnmarkAsync(PdfMarkKind.Border, "Đã bỏ viền trang");
        }

        if (answer != FormAnswer.Accept || ReadPages(pagesText.Text) is not { } pages)
        {
            return;
        }

        var (stroke, line) = (colors[color.SelectedIndex], widths[width.SelectedIndex]);
        await MarkAsync(PdfMarkKind.Border, pages, (_, s) => Frame(s, margins[margin.SelectedIndex], stroke, line, twice.IsChecked), "Đã đặt viền trang");
    }

    private static PdfPageMark Frame(PdfPageSize size, double margin, int stroke, double line, bool twice)
    {
        PdfShape At(double at) => PdfShape.Box(PdfShapeKind.Rectangle, new PdfRect(at, at, size.Width - 2 * at, size.Height - 2 * at)) with { Stroke = stroke, Width = line };
        return new PdfPageMark([], twice ? [At(margin), At(margin + 3 + 2 * line)] : [At(margin)]);
    }

    // ---- Trang ----

    [RelayCommand]
    private Task InsertBlankPageAsync() => !CanEdit || Document is not { } document ? Task.CompletedTask
        : EditAsync(d => d.InsertBlankPageAsync(CurrentPage + 1, document.Pages[CurrentPage]), "Không thêm được trang", [CurrentPage + 1]);

    [RelayCommand(CanExecute = nameof(HasSelectedPages))]
    private Task DuplicatePagesAsync()
    {
        var pages = SelectedPages;
        return CanEdit && HasSelectedPages ? EditAsync(d => d.DuplicatePagesAsync(pages, pages[^1] + 1), "Không nhân đôi được trang", [.. Enumerable.Range(pages[^1] + 1, pages.Count)]) : Task.CompletedTask;
    }

    /// <summary>Lưu các trang đang chọn thành một file riêng, file đang mở giữ nguyên.</summary>
    [RelayCommand(CanExecute = nameof(HasSelectedPages))]
    private async Task ExtractPagesAsync()
    {
        var pages = SelectedPages;
        if (pages.Count == 0 || IsBusy || !await licenseDialog.AllowAsync() || !await CommitTextAsync() || !await EnsureCanCopyAsync() || Document is not { } document)
        {
            return;
        }

        await RunBusyAsync(async () =>
        {
            var name = pages.Count == 1 ? $"trang-{pages[0] + 1}" : $"trang-{pages[0] + 1}-{pages[^1] + 1}";
            if (await SavePdfDialog.ShowAsync(Path.GetDirectoryName(document.Path)!, $"{Path.GetFileNameWithoutExtension(FileName)}_{name}.pdf") is not { } path)
            {
                return;
            }

            if (IsOriginal(path))
            {
                Toast.Warning("Chọn tên khác", "Không ghi các trang tách ra đè lên file đang mở.");
                return;
            }

            exporter.Report(await document.ExportPagesAsync([(path, pages)]), $"Đã lưu {pages.Count} trang ra file riêng", path);
        }, "Không tách được trang");
    }

    // ---- Xuất ----

    [RelayCommand]
    private Task ExportImagesAsync() => ExportAsync(d => exporter.ExportImagesAsync(d, FileName), "Không xuất được ảnh");

    /// <summary>"xlsx" hoặc "txt".</summary>
    [RelayCommand]
    private Task ExportTextAsync(string format) => ExportAsync(d => exporter.ExportTextAsync(d, FileName, format), "Không xuất được chữ");

    private async Task ExportAsync(Func<IPdfDocument, Task> export, string errorMessage)
    {
        if (!IsBusy && await licenseDialog.AllowAsync() && await CommitTextAsync() && await EnsureCanCopyAsync() && Document is { } document)
        {
            await RunBusyAsync(() => export(document), errorMessage);
        }
    }

    // ---- Xem ----

    [RelayCommand]
    private async Task ShowInfoAsync()
    {
        if (IsBusy || !await CommitTextAsync())
        {
            return;
        }

        await RunBusyAsync(async () =>
        {
            if (Document is not { } document)
            {
                return;
            }

            var info = await document.ReadInfoAsync();
            var lines = (await PdfExporter.ReadAllTextAsync(document)).SelectMany(t => t.Lines).Select(l => l.Text).ToList();
            var words = lines.Sum(l => l.Split([' ', '\u00A0'], StringSplitOptions.RemoveEmptyEntries).Count(w => w.Any(char.IsLetterOrDigit)));
            var size = document.Pages[CurrentPage];
            var file = new FileInfo(_savedPath ?? document.Path);
            (string, string)[] rows =
            [
                ("Tên file", FileName),
                ("Thư mục", file.DirectoryName ?? string.Empty),
                ("Dung lượng", !file.Exists ? "Không còn trên đĩa" : file.Length < 1_000_000 ? (file.Length / 1000.0).ToString("0.# KB", Vietnamese) : (file.Length / 1_000_000.0).ToString("0.## MB", Vietnamese)),
                ("Số trang", $"{document.Pages.Count}"),
                ("Khổ trang đang xem", string.Create(Vietnamese, $"{size.Width / 72 * 2.54:0.#} × {size.Height / 72 * 2.54:0.#} cm")),
                ("Số từ", words.ToString("N0", Vietnamese)),
                ("Số ký tự", lines.Sum(l => l.Length).ToString("N0", Vietnamese)),
                ("Số dòng", lines.Count.ToString("N0", Vietnamese)),
                ("Tiêu đề", info.Title),
                ("Tác giả", info.Author),
                ("Tạo bằng", info.Creator),
            ];
            var grid = new Grid { ColumnDefinitions = [new(new GridLength(140)), new(GridLength.Star)], RowSpacing = 8, ColumnSpacing = 12 };
            foreach (var (label, value) in rows.Where(r => r.Item2.Length > 0))
            {
                var row = grid.RowDefinitions.Count;
                grid.RowDefinitions.Add(new RowDefinition(GridLength.Auto));
                grid.Add(new Label { Text = label, FontSize = 13, Opacity = 0.7 }, 0, row);
                grid.Add(new Label { Text = value, FontSize = 13, LineBreakMode = LineBreakMode.CharacterWrap }, 1, row);
            }

            await FormDialog.ShowAsync("Thông tin file", null, "Đóng", null, (string.Empty, grid));
        }, "Không đọc được thông tin file");
    }

    [RelayCommand]
    private async Task GoToPageAsync()
    {
        if (Document is not { } document || IsBusy || !await CommitTextAsync())
        {
            return;
        }

        var input = new Input { Text = $"{CurrentPage + 1}", Keyboard = Keyboard.Numeric };
        if (await FormDialog.ShowAsync("Tới trang", $"File có {document.Pages.Count} trang.", "Tới", null, ("Số trang", input)) == FormAnswer.Accept)
        {
            if (int.TryParse(input.Text, out var page) && page >= 1 && page <= document.Pages.Count)
            {
                await JumpToAsync(page - 1);
            }
            else
            {
                Toast.Warning("Số trang chưa đúng", $"Nhập số trang từ 1 đến {document.Pages.Count}.");
            }
        }
    }
}
