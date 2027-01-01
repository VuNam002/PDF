using PdfTricc.Application.Common.Interfaces;
using PdfTricc.Application.Common.Models;
using PdfTricc.Features.Editor.Services;
using PdfTricc.Features.Editor.Views;
using PdfTricc.UI.Controls;

namespace PdfTricc.Features.Editor.Pages;

/// <summary>Chèn hình ảnh, hình vẽ, bảng, ghi chú, liên kết, ngày tháng, ký hiệu.</summary>
public sealed partial class EditorPageViewModel
{
    private readonly Dictionary<int, Task<IReadOnlyList<PdfNote>>> _notes = [];
    private (int Rows, int Columns) _table = (3, 3);

    /// <summary>Chữ soạn sẵn (ngày tháng, ký hiệu) chờ bấm vào trang để đặt.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ToolHint))]
    private string? _snippet;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(StrokeColorView))]
    private int _strokeColor = 0xFF0000;

    /// <summary>Màu tô bên trong hình, null là để trống.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(FillColorView))]
    private int? _fillColor;

    [ObservableProperty]
    private double _strokeWidth = 1.5;

    public IReadOnlyList<double> StrokeWidths { get; } = [0.5, 1, 1.5, 2, 3, 5, 8];

    public Color StrokeColorView => ToColor(StrokeColor);

    public Color FillColorView => FillColor is { } fill ? ToColor(fill) : Colors.Transparent;

    /// <summary>Đang gõ mà chọn ký hiệu, ngày tháng: chèn vào chỗ con trỏ.</summary>
    public event EventHandler<string>? SnippetInserted;

    private static Color ToColor(int value) => Color.FromRgb(value >> 16 & 255, value >> 8 & 255, value & 255);

    [RelayCommand]
    private async Task InsertPictureAsync()
    {
        if (IsBusy || !CanEdit || !await CommitTextAsync())
        {
            return;
        }

        if (await PickPictureFileAsync("Chọn hình ảnh") is { } file)
        {
            await RunBusyAsync(async () => await PlacePictureAsync(await ImageFiles.LoadAsync(file.FullPath)), "Không chèn được hình");
        }
    }

    internal static Task<FileResult?> PickPictureFileAsync(string title) => FilePicker.Default.PickAsync(new PickOptions
    {
        PickerTitle = title,
        FileTypes = new FilePickerFileType(new Dictionary<DevicePlatform, IEnumerable<string>> { [DevicePlatform.WinUI] = [".png", ".jpg", ".jpeg", ".bmp", ".gif", ".tif", ".tiff", ".webp"] }),
    });

    // Đặt giữa chỗ vừa bấm trên trang, hoặc giữa trang; to quá thì thu lại còn 7/10 trang.
    private async Task PlacePictureAsync(PdfPicture picture, int? onPage = null)
    {
        if (Document is not { } document)
        {
            return;
        }

        var page = onPage ?? CurrentPage;
        var size = document.Pages[page];
        var scale = Math.Min(1, Math.Min(size.Width * 0.7 / picture.Bounds.Width, size.Height * 0.7 / picture.Bounds.Height));
        var (width, height) = (picture.Bounds.Width * scale, picture.Bounds.Height * scale);
        var (x, y) = _lastPress is { } press && press.Page == page ? (press.X, press.Y) : (size.Width / 2, size.Height / 2);
        var at = new PdfRect(x - width / 2, y - height / 2, width, height).FitInside(size);
        if (await document.PasteAsync([page], await document.CopyPictureAsync(page, picture), at) is not { } items)
        {
            ExplainUnsafe();
            return;
        }

        Tool = EditorTool.Select;
        AfterEdit(document, null);
        Selection = new ItemSelection(page, items, Pasted: true);
        _placed = null;
    }

    /// <summary>Vừa kéo xong một hình trên trang.</summary>
    public Task DrawAsync(int page, IReadOnlyList<PdfPoint> points) => !CanEdit ? Task.CompletedTask : RunBusyAsync(async () =>
    {
        PdfShapeKind? kind = Tool switch
        {
            EditorTool.Rectangle => PdfShapeKind.Rectangle,
            EditorTool.Ellipse => PdfShapeKind.Ellipse,
            EditorTool.Line => PdfShapeKind.Line,
            EditorTool.Arrow => PdfShapeKind.Arrow,
            EditorTool.Pen => PdfShapeKind.Pen,
            EditorTool.Table => PdfShapeKind.Table,
            _ => null,
        };
        if (kind is not { } shape || Document is not { } document)
        {
            return;
        }

        var drawn = new PdfShape(shape, points)
        {
            Stroke = StrokeColor,
            Fill = shape is PdfShapeKind.Rectangle or PdfShapeKind.Ellipse or PdfShapeKind.Table ? FillColor : null,
            Width = StrokeWidth,
            Rows = _table.Rows,
            Columns = _table.Columns,
        };
        if (!await document.AddShapesAsync(page, [drawn]))
        {
            ExplainUnsafe();
            return;
        }

        AfterEdit(document, null);
        if (Tool != EditorTool.Pen) // bút thì vẽ tiếp nhiều nét
        {
            Tool = EditorTool.Select;
            Selection = (await ReadItemsAsync(page)).Where(i => i.Kind == PdfItemKind.Shape).MaxBy(i => i.Objects[0]) is { } item ? new ItemSelection(page, [item]) : null;
        }
    }, "Không vẽ được");

    [RelayCommand]
    private async Task InsertTableAsync()
    {
        if (!CanEdit || IsBusy || !await CommitTextAsync())
        {
            return;
        }

        var (rows, columns) = (new Input { Text = _table.Rows.ToString(), Keyboard = Keyboard.Numeric }, new Input { Text = _table.Columns.ToString(), Keyboard = Keyboard.Numeric });
        if (await FormDialog.ShowAsync("Kẻ bảng", "Chọn số hàng, số cột rồi kéo khung trên trang. Gõ chữ vào ô bằng “Thêm chữ”.", "Tiếp tục", null, ("Số hàng", rows), ("Số cột", columns)) != FormAnswer.Accept)
        {
            return;
        }

        if (!int.TryParse(rows.Text, out var r) || !int.TryParse(columns.Text, out var c) || r is < 1 or > 100 || c is < 1 or > 50)
        {
            Toast.Warning("Số hàng, cột chưa đúng", "Số hàng từ 1 đến 100, số cột từ 1 đến 50.");
            return;
        }

        _table = (r, c);
        Selection = null;
        Tool = EditorTool.Table;
    }

    /// <summary>Đang gõ thì chèn vào chỗ con trỏ; không thì bấm vào trang để đặt.</summary>
    public void Insert(string text)
    {
        if (Editing is not null)
        {
            SnippetInserted?.Invoke(this, text);
        }
        else if (CanEdit)
        {
            Selection = null;
            Tool = EditorTool.AddText;
            Snippet = text;
        }
    }

    [RelayCommand]
    private void InsertDate(string format) => Insert(DateTime.Now.ToString(format, Vietnamese));

    // ---- Ghi chú ----

    private Task<IReadOnlyList<PdfNote>> ReadNotesAsync(int page) =>
        Document is not { } document ? Task.FromResult<IReadOnlyList<PdfNote>>([])
        : _notes.TryGetValue(page, out var notes) ? notes : _notes[page] = document.ReadNotesAsync(page);

    public async Task<PdfNote?> FindNoteAsync(int page, double x, double y) => (await ReadNotesAsync(page)).LastOrDefault(n => n.Bounds.Contains(x, y));

    public async Task AddNoteAsync(int page, double x, double y)
    {
        if (!CanEdit || IsBusy)
        {
            return;
        }

        var text = new Textarea { HeightRequest = 120 };
        if (await FormDialog.ShowAsync("Ghi chú mới", null, "Thêm", null, (string.Empty, text)) == FormAnswer.Accept && !string.IsNullOrWhiteSpace(text.Text))
        {
            Tool = EditorTool.Select;
            await EditAsync(d => d.AddNoteAsync(page, x, y, text.Text.Trim()), "Không thêm được ghi chú");
        }
    }

    public async Task OpenNoteAsync(int page, PdfNote note)
    {
        if (IsBusy)
        {
            return;
        }

        var text = new Textarea { HeightRequest = 120, Text = note.Text, IsReadOnly = !note.CanChange || !CanEdit };
        if (text.IsReadOnly)
        {
            await FormDialog.ShowAsync("Ghi chú", CanEdit ? "Ghi chú này do chương trình khác tạo nên chỉ xem được." : null, "Đóng", null, (string.Empty, text));
            return;
        }

        var answer = await FormDialog.ShowAsync("Ghi chú", null, "Lưu", "Xoá ghi chú", (string.Empty, text));
        if (answer != FormAnswer.Cancel)
        {
            var after = answer == FormAnswer.Remove || string.IsNullOrWhiteSpace(text.Text) ? null : text.Text.Trim();
            await EditAsync(d => d.ChangeNoteAsync(page, note, after), "Không sửa được ghi chú");
        }
    }

    // ---- Liên kết ----

    [RelayCommand]
    private async Task InsertLinkAsync()
    {
        if (IsBusy || !NeedText() || Selection is not { } selection)
        {
            return;
        }

        var input = new Input { Placeholder = "https://… hoặc địa chỉ email" };
        if (await FormDialog.ShowAsync("Gắn liên kết", "Bấm vào chữ này trong trình đọc PDF sẽ mở địa chỉ bên dưới.", "Gắn", null, ("Địa chỉ", input)) != FormAnswer.Accept || string.IsNullOrWhiteSpace(input.Text))
        {
            return;
        }

        if (ToAddress(input.Text.Trim()) is not { } address)
        {
            Toast.Warning("Địa chỉ chưa đúng", "Nhập địa chỉ web như https://example.com, hoặc một địa chỉ email.");
            return;
        }

        await RunBusyAsync(async () =>
        {
            if (Document is not { } document)
            {
                return;
            }

            var areas = SelectedTexts.Select(i => i.Bounds).ToList();
            var lines = areas.Where(b => b.Width >= b.Height).Select(b => LineAt(b, UnderlineAt(b), 0x0563C1)).ToList();
            if (!await document.AddLinkAsync(selection.Page, areas, address, lines))
            {
                ExplainUnsafe();
                return;
            }

            AfterEdit(document, null);
            await ReselectAsync(selection);
            Toast.Success("Đã gắn liên kết", address);
        }, "Không gắn được liên kết");
    }

    private static string? ToAddress(string text)
    {
        var full = text.Contains("://", StringComparison.Ordinal) || text.StartsWith("mailto:", StringComparison.OrdinalIgnoreCase) ? text
            : text.Contains('@') && !text.Contains('/') ? "mailto:" + text : "https://" + text;
        return Uri.TryCreate(full, UriKind.Absolute, out var uri) && uri.Scheme is "http" or "https" or "mailto" && !text.Contains(' ') ? uri.AbsoluteUri : null;
    }
}
