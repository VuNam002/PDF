using System.Text.RegularExpressions;
using PdfTricc.Application.Common.Models;

namespace PdfTricc.Features.Editor.Pages;

public enum EditorTool
{
    Select,
    EditText,
    AddText,
    Signature,
    Cover,
    Rectangle,
    Ellipse,
    Line,
    Arrow,
    Pen,
    Table,
    Note,
    Painter,
    Hand,
    Capture,
    Stamp,
}

/// <summary>Một lần gõ: sửa một dòng, một đoạn, hoặc thêm chữ mới. Toạ độ tính như <see cref="PdfTextLine"/>.</summary>
/// <param name="ClickX">Chỗ bấm chuột, để đặt con trỏ.</param>
public sealed record TextEditSession(int Page, PdfTextDraft Draft, double ClickX, double ClickY)
{
    /// <summary>Dòng đầu của chỗ đang sửa; null là chữ mới.</summary>
    public PdfTextLine? Line => Draft.IsNew ? null : Draft.Place.Lines[0];

    /// <summary>Phần đang bôi đen; dài 0 là không bôi gì, đổi kiểu thì đổi tất cả.</summary>
    public (int Start, int Length) Selected { get; set; }

    /// <summary>Số thứ tự nếu người dùng bấm đánh số.</summary>
    public int Number { get; init; } = 1;

    /// <summary>Chữ và kiểu lúc mới mở, khi sửa chữ trong ảnh scan; chưa đổi gì thì đóng lại không che.</summary>
    public (string Text, PdfTextLook Look)? Original { get; init; }

    public bool IsUntouched => Original is var (text, look) && Draft.Text == text && Draft.Spans.Count == 0 && Draft.Place.Style == look.Place.Style && Draft.Look.Format == look.Format;

    /// <summary>Phần còn lại của dòng trong ảnh, dời theo chữ đang gõ.</summary>
    public PickTail? Tail { get; init; }

    /// <summary>Kiểu đoạn lúc mới mở.</summary>
    public PdfParagraphFormat Format { get; init; } = new(PdfAlign.Left);
}

/// <summary>Sửa chữ, đổi font, thêm chữ (UC02).</summary>
public sealed partial class EditorPageViewModel
{
    private static readonly double[] CommonSizes = [6, 7, 8, 9, 10, 10.5, 11, 11.5, 12, 12.5, 13, 13.5, 14, 15, 16, 18, 20, 22, 24, 26, 28, 32, 36, 48, 72];

    private readonly Dictionary<int, Task<PdfPageText>> _texts = []; // chữ của các trang đã đọc, bỏ đi mỗi khi nội dung đổi
    private PdfTextStyle _newTextStyle = new("Times New Roman", 13, false, false, 0); // kiểu dùng gần nhất khi thêm chữ
    private long _escapedAt;
    private bool _loadingStyle; // đang hiện kiểu của dòng được bấm, không phải người dùng chọn

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ToolHint))]
    private EditorTool _tool;

    /// <summary>Ô gõ đang mở, null là không sửa gì. Chưa ghi vào file cho tới khi <see cref="CommitTextAsync"/>.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsEditingText))]
    private TextEditSession? _editing;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(TextFamily))]
    [NotifyPropertyChangedFor(nameof(TextSize))]
    [NotifyPropertyChangedFor(nameof(TextBold))]
    [NotifyPropertyChangedFor(nameof(TextItalic))]
    [NotifyPropertyChangedFor(nameof(TextColor))]
    private PdfTextStyle _textStyle = new("Times New Roman", 13, false, false, 0);

    [ObservableProperty]
    private IReadOnlyList<string> _fontChoices = engine.FontFamilies;

    [ObservableProperty]
    private IReadOnlyList<double> _sizeChoices = CommonSizes;

    public bool IsEditingText => Editing is not null;

    /// <summary>Đổi được font, cỡ, màu: đang gõ, đang chọn chữ, hoặc đang dùng công cụ sẽ gõ chữ mới.</summary>
    public bool CanFormat => IsEditingText || CanMark || Tool is EditorTool.AddText or EditorTool.Cover;

    public string ToolHint => Tool switch
    {
        EditorTool.EditText => "Bấm vào dòng chữ rồi gõ thẳng trên trang. Bôi đen rồi bấm chuột phải để đổi phông, màu. Bấm ra ngoài để nhận, Esc để bỏ.",
        EditorTool.AddText when Snippet is { } text => $"Bấm vào chỗ cần đặt “{text}”.",
        EditorTool.AddText => "Bấm vào chỗ trống trên trang để gõ chữ mới.",
        EditorTool.Stamp => "Bấm vào chỗ cần đóng dấu. Esc để thôi.",
        EditorTool.Signature => "Kéo khung quanh chữ ký hoặc con dấu cần lấy.",
        EditorTool.Cover => "Kéo khung quanh chữ cũ rồi gõ chữ mới. Chữ cũ chỉ bị che, vẫn còn trong file: đừng dùng để giấu thông tin mật.",
        EditorTool.Rectangle or EditorTool.Ellipse or EditorTool.Table => "Kéo khung trên trang để vẽ. Esc để thôi.",
        EditorTool.Line or EditorTool.Arrow => "Kéo từ điểm đầu tới điểm cuối. Esc để thôi.",
        EditorTool.Pen => "Giữ chuột và vẽ. Vẽ xong bấm Esc.",
        EditorTool.Note => "Bấm vào chỗ cần đặt ghi chú.",
        EditorTool.Capture => "Kéo khung quanh phần cần chụp. Ảnh được chép sẵn, dán được vào Word, email…",
        EditorTool.Painter => "Bấm vào dòng chữ cần áp dụng định dạng vừa sao chép.",
        _ => string.Empty,
    };

    // Danh sách chọn gán null trong lúc đổi danh sách: bỏ qua.
    public string? TextFamily
    {
        get => TextStyle.Family;
        set => TextStyle = string.IsNullOrEmpty(value) ? TextStyle : TextStyle with { Family = value };
    }

    public double? TextSize
    {
        get => TextStyle.Size;
        set => TextStyle = value is > 0 ? TextStyle with { Size = value.Value } : TextStyle;
    }

    public bool TextBold
    {
        get => TextStyle.Bold;
        set => TextStyle = TextStyle with { Bold = value };
    }

    public bool TextItalic
    {
        get => TextStyle.Italic;
        set => TextStyle = TextStyle with { Italic = value };
    }

    public Color TextColor => Color.FromRgb(TextStyle.Color >> 16 & 255, TextStyle.Color >> 8 & 255, TextStyle.Color & 255);

    partial void OnContentVersionChanged(int value)
    {
        _texts.Clear();
        ClearItems();
        TrimOrganize();
        if (IsFinding)
        {
            FindAsync(show: _findFrom is not null).FireAndForget();
        }
    }

    [RelayCommand]
    private async Task ChooseToolAsync(EditorTool tool)
    {
        if (!await CommitTextAsync())
        {
            return;
        }

        Snippet = null;

        // Bấm lại công cụ đang dùng thì tắt nó.
        Tool = (CanEdit || tool is EditorTool.Hand or EditorTool.Capture) && Tool != tool ? tool : EditorTool.Select;
        if (Tool != EditorTool.Select)
        {
            Selection = null;
        }

        if (Tool == EditorTool.EditText)
        {
            ExplainNoText((await ReadTextAsync(CurrentPage)).Kind);
        }
    }

    private Task<PdfPageText> ReadTextAsync(int page)
    {
        if (Document is not { } document)
        {
            return Task.FromResult(new PdfPageText(PdfPageTextKind.Empty, []));
        }

        return _texts.TryGetValue(page, out var text) ? text : _texts[page] = document.ReadTextAsync(page);
    }

    public async Task<PdfTextLine?> FindLineAsync(int page, double x, double y) =>
        (await ReadTextAsync(page)).Lines.Where(l => l.Contains(x, y)).MinBy(l => l.Width * l.Height);

    private bool ExplainNoText(PdfPageTextKind kind)
    {
        if (kind == PdfPageTextKind.Scan)
        {
            Toast.Info("Trang scan", "Trang này là ảnh scan nên không có chữ để sửa. Bạn có thể dùng “Che và gõ đè”.");
        }
        else if (kind == PdfPageTextKind.Locked)
        {
            Toast.Info("Không sửa được chữ trên trang này", "Chữ nằm trong một khối lồng mà phần mềm chưa sửa được.");
        }

        return kind is PdfPageTextKind.Scan or PdfPageTextKind.Locked;
    }

    /// <summary>Bấm vào trang khi đang dùng công cụ chữ: mở ô gõ ở dòng được bấm, hoặc ở chỗ trống nếu là thêm chữ.</summary>
    public async Task BeginTextAsync(int page, double x, double y)
    {
        if (!CanEdit || IsBusy || Editing is not null)
        {
            return;
        }

        // Thêm chữ mà bấm trúng dòng có sẵn thì gõ tiếp vào dòng đó, không chồng chữ mới lên. Dòng chấm để điền thì vẫn đặt chữ lên trên.
        var intoLine = Tool == EditorTool.AddText && Snippet is null && await FindLineAsync(page, x, y) is { } under
            && !IsLegacyFont(under) && !Regex.IsMatch(under.Text, @"[._…]{3,}|…");
        if (Editing is not null)
        {
            return;
        }

        if (Tool == EditorTool.AddText && !intoLine)
        {
            var place = new PdfTextPlace([], x, y + _newTextStyle.Size * 0.35, _newTextStyle); // chỗ bấm nằm giữa chiều cao chữ
            var typed = Snippet ?? string.Empty;
            Snippet = null;
            Begin(new TextEditSession(page, new PdfTextDraft(place, typed), x, y), _newTextStyle);
            return;
        }

        var text = await ReadTextAsync(page);
        var tool = Tool;
        if ((tool != EditorTool.EditText && !intoLine) || Editing is not null || ExplainNoText(text.Kind) || await FindLineAsync(page, x, y) is not { } line)
        {
            return;
        }

        if (IsLegacyFont(line))
        {
            ExplainLegacyFont();
            return;
        }

        var baseline = line.Width > line.Height || line.Text.Length < 3 ? line.Y + line.Height * 0.95 / 1.2 : line.Y + line.Style.Size;
        TextEditSession Session(IReadOnlyList<PdfTextLine> lines) =>
            new(page, new PdfTextDraft(new PdfTextPlace(lines, lines[0].X, baseline, line.Style), PdfParagraph.Join(lines)) { Marker = PdfParagraph.MarkerOf(text.Lines, lines[0]) }, x, y)
            {
                Number = PdfParagraph.NumberFor(text.Lines, lines[0], Document!.Pages[page].Width),
                Format = PdfParagraph.Read(text.Lines, lines, Document.Pages[page].Width),
            };

        var session = Session(await FindParagraphAsync(page, x, y));
        if (session.Draft.Place.Lines.Count > 1 && await PreviewTextAsync(session, 200) is null)
        {
            session = Session([line]); // cả đoạn mà không vẽ trước được thì không gõ được trên nhiều dòng
        }

        if (Editing is null && !IsBusy && Tool == tool)
        {
            Begin(session, line.Style);
        }
    }

    /// <summary>Các dòng của đoạn văn ở chỗ này: sửa thì chữ dồn qua lại giữa chúng. Mục lục, bảng, nhiều cột thì chỉ có một dòng.</summary>
    public async Task<IReadOnlyList<PdfTextLine>> FindParagraphAsync(int page, double x, double y) =>
        await FindLineAsync(page, x, y) is { } line && Document is { } document && page < document.Pages.Count
            ? PdfParagraph.Of((await ReadTextAsync(page)).Lines, line, document.Pages[page].Width) : [];

    /// <summary>Hình của chữ đang gõ để hiện ngay trên trang; null thì hiện ô gõ thường.</summary>
    public async Task<PdfTextPreview?> PreviewTextAsync(TextEditSession editing, int pixelWidth)
    {
        if (Document is not { } document || pixelWidth <= 0)
        {
            return null;
        }

        try
        {
            var draft = editing.Draft;
            return await document.PreviewTextAsync(editing.Page, draft.Place, draft.Text, draft.Spans, pixelWidth, draft.Look.Format);
        }
        catch (Exception ex)
        {
            Log.Warning(ex, "Không vẽ trước được chữ đang gõ");
            return null;
        }
    }

    /// <summary>Phím lên, xuống: đang ở dòng đầu hoặc cuối của đoạn thì nhận chữ rồi sang dòng kế trên hoặc dưới, con trỏ giữ hoành độ <paramref name="x"/>.</summary>
    public async Task MoveLineAsync(bool up, double x)
    {
        if (IsBusy || Editing is not { Draft: { IsNew: false } draft, Page: var page })
        {
            return;
        }

        var line = up ? draft.Place.Lines[0] : draft.Place.Lines[^1];

        static double Middle(PdfTextLine l) => l.Y + l.Height / 2;
        var beyond = (await ReadTextAsync(page)).Lines.Where(l => l.Width > l.Height || l.Text.Length < 3)
            .Where(l => up ? Middle(line) - Middle(l) > 0.5 * line.Height : Middle(l) - Middle(line) > 0.5 * line.Height).ToList();
        if (beyond.Count == 0)
        {
            return;
        }

        double Away(PdfTextLine l) => Math.Max(0, Math.Max(l.X - x, x - l.X - l.Width));
        var nearest = beyond.Min(l => Math.Abs(Middle(l) - Middle(line)));
        var next = beyond.Where(l => Math.Abs(Middle(l) - Middle(line)) < nearest + 0.4 * line.Height).MinBy(Away)!;
        if (await CommitTextAsync() && Editing is null)
        {
            Tool = EditorTool.EditText;
            await BeginTextAsync(page, Math.Clamp(x, next.X, next.X + next.Width), Middle(next));
        }
    }

    /// <summary>Vừa kéo khung quanh chữ cần che: mở ô gõ ngay trong khung (F14).</summary>
    public async Task BeginCoverAsync(int page, PdfRect area)
    {
        if (!CanEdit || IsBusy || !await CommitTextAsync())
        {
            return;
        }

        // Cỡ chữ vừa chiều cao khung, nhưng không to hơn cỡ đang dùng.
        var size = CommonSizes.LastOrDefault(s => s <= area.Height * 0.85, CommonSizes[0]);
        var style = _newTextStyle with { Size = Math.Min(size, _newTextStyle.Size) };
        var place = new PdfTextPlace([], area.X + 2, area.Y + area.Height / 2 + style.Size * 0.35, style, area);
        Begin(new TextEditSession(page, new PdfTextDraft(place, string.Empty), area.X, area.Y), style);
    }

    private static bool IsLegacyFont(PdfTextLine line) => PdfTextStyle.IsLegacyFont(line.Style.Family);

    private void ExplainLegacyFont() => Toast.Info("Chưa sửa được dòng này", "Dòng này dùng font mã cũ (TCVN3 hoặc VNI) nên phần mềm chưa sửa được.");

    private void Begin(TextEditSession session, PdfTextStyle style)
    {
        ShowStyle(style);
        Editing = session;
    }

    // Gõ xong thì khung phông chữ trở về kiểu của chữ sẽ gõ.
    partial void OnEditingChanged(TextEditSession? value)
    {
        ShowParagraph(value);
        if (value is null)
        {
            ShowStyle(_newTextStyle);
        }
    }

    /// <summary>Đóng thanh định dạng đang mở ở chuột phải; null là không mở. Phím Esc đóng nó trước.</summary>
    public Action? CloseMenu { get; set; }

    public void CancelText() => Editing = null;

    /// <summary>Bấm đúp vào một dòng chữ: sửa luôn, không cần đổi công cụ trước.</summary>
    public async Task EditLineAsync(int page, double x, double y)
    {
        if (CanEdit && !IsBusy)
        {
            Selection = null;
            Tool = EditorTool.EditText;
            await BeginTextAsync(page, x, y);
        }
    }

    /// <summary>Phím Esc: bỏ chữ đang gõ; không gõ gì thì thôi dùng công cụ. false là không có gì để làm.</summary>
    public bool Escape()
    {
        if (AutoScroll > 0)
        {
            AutoScroll = 0;
            return true;
        }

        if (CloseMenu is { } close)
        {
            _escapedAt = Environment.TickCount64;
            CloseMenu = null;
            close();
            return true;
        }

        // Một lần bấm có thể tới cả từ ô gõ lẫn từ phím tắt của cửa sổ.
        if (Environment.TickCount64 - _escapedAt < 100)
        {
            return true;
        }

        if (!IsBusy && Organize != OrganizeMode.None)
        {
            Organize = OrganizeMode.None;
            return true;
        }

        if (IsBusy || (Editing is null && Tool == EditorTool.Select && Selection is null && Picked is null && !IsFinding))
        {
            return false;
        }

        _escapedAt = Environment.TickCount64;
        if (Editing is not null)
        {
            CancelText();
        }
        else if (Picked is not null)
        {
            Picked = null;
        }
        else if (Selection is not null)
        {
            Selection = null;
        }
        else if (Tool != EditorTool.Select)
        {
            Tool = EditorTool.Select;
            Snippet = null;
        }
        else
        {
            CloseFind();
        }

        return true;
    }

    /// <summary>
    /// Ghi chữ đang gõ vào file. Mọi thao tác khác phải gọi trước khi làm; false là người dùng chọn gõ tiếp hoặc phải sửa lại, nên đừng làm nữa.
    /// </summary>
    public async Task<bool> CommitTextAsync()
    {
        if (Editing is not { } editing)
        {
            return true;
        }

        var done = false;
        await RunBusyAsync(async () => done = await CommitTextCoreAsync(editing), "Không sửa được chữ");
        return done;
    }

    private async Task<bool> CommitTextCoreAsync(TextEditSession editing)
    {
        if (Document is not { } document)
        {
            return true;
        }

        var (draft, place) = (editing.Draft, editing.Draft.Place);
        if (editing.IsUntouched)
        {
            Close();
            return true;
        }

        var fit = PdfTextFit.Ask;
        while (true)
        {
            var result = editing.Tail is { } tail
                ? await WriteTailAsync(document, editing, tail.After)
                : await document.WriteTextAsync(editing.Page, place, draft.Text, draft.Spans, fit, draft.Look.Format);
            switch (result.Status)
            {
                case PdfTextStatus.Success:
                    Close();
                    AfterEdit(document, null);
                    if (result.Detail is { } font)
                    {
                        Toast.Info("Đã đổi font", $"Font gốc thiếu ký tự. Đã dùng {font} thay thế.");
                    }

                    return true;

                case PdfTextStatus.Unchanged:
                    Close();
                    return true;

                case PdfTextStatus.Overflow:
                    if (fit == PdfTextFit.Wrap)
                    {
                        Toast.Warning("Không tách được sang trang mới", "Hãy rút ngắn chữ hoặc chọn thu nhỏ chữ.");
                        return false;
                    }

                    var choice = place.Cover is null
                        ? await AppNavigator.ChooseAsync("Trang hết chỗ", "Chữ dài thêm nên phần cuối trang không còn chỗ. Thu nhỏ chữ vừa gõ hay đưa phần cuối sang trang mới?", "Thu nhỏ chữ", "Sang trang mới", "Sửa tiếp", MessageKind.PageFull)
                        : place.Frame is { Rows: > 1 }
                        ? await AppNavigator.ChooseAsync("Đoạn chữ dài hơn chỗ cũ", "Chữ mới lấn xuống nội dung bên dưới. Thu nhỏ cho vừa hay cứ để tràn xuống?", "Thu nhỏ chữ", "Để tràn xuống", "Sửa tiếp", MessageKind.LongText)
                        : await AppNavigator.ChooseAsync("Dòng chữ quá dài", "Dòng chữ vượt lề phải. Thu nhỏ chữ hay tự tách dòng?", "Thu nhỏ chữ", "Tách dòng", "Sửa tiếp", MessageKind.LongText);
                    if (choice is null)
                    {
                        return false;
                    }

                    fit = choice.Value ? PdfTextFit.Shrink : PdfTextFit.Wrap;
                    break;

                case PdfTextStatus.MissingGlyph:
                    Toast.Error("Có ký tự không dùng được", $"Không font nào có ký tự “{result.Detail}”. Hãy xoá ký tự đó.");
                    return false;

                case PdfTextStatus.LegacyFont:
                    Close();
                    ExplainLegacyFont();
                    return true;

                default:
                    Close();
                    Toast.Warning("Không sửa được trang này", "Trang có phông hoặc hình mà phần mềm chưa ghi lại đúng được nếu sửa. Trang được giữ nguyên.");
                    return true;
            }
        }

        void Close()
        {
            if (draft.IsNew && editing.Original is null)
            {
                _newTextStyle = place.Cover is null ? place.Style : place.Style with { Size = _newTextStyle.Size }; // cỡ khi che là theo khung
            }

            Editing = null;
        }
    }

    private static PdfTextChange Difference(PdfTextStyle old, PdfTextStyle now) => new(
        now.Family == old.Family ? null : now.Family,
        now.Size == old.Size ? null : now.Size,
        now.Bold == old.Bold ? null : now.Bold,
        now.Italic == old.Italic ? null : now.Italic,
        now.Color == old.Color ? null : now.Color);
}
