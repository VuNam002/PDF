using System.Globalization;
using PdfTricc.Application.Common.Interfaces;
using PdfTricc.Application.Common.Models;

namespace PdfTricc.Features.Editor.Pages;

/// <summary>Định dạng chữ đang chọn: phông, cỡ, đậm, nghiêng, màu, gạch chân, gạch ngang, tô sáng, chữ hoa/thường, chổi định dạng, căn chỉnh.</summary>
public sealed partial class EditorPageViewModel
{
    private const double LineShare = 1.2; // khung dòng chữ cao 1,2 lần cỡ chữ, chân chữ ở 0,95

    private static readonly CultureInfo Vietnamese = CultureInfo.GetCultureInfo("vi-VN");

    private static PdfTextStyle? _copiedStyle; // dùng chung cho mọi tab

    private IReadOnlyList<PdfPageItem> SelectedTexts => Selection?.Items.Where(i => i.Kind == PdfItemKind.Text).ToList() ?? [];

    public bool HasSelectedText => Selection?.Items.Any(i => i.Kind == PdfItemKind.Text) == true;

    partial void OnSelectionChanged(ItemSelection? value)
    {
        LeaveOrganize(value is not null);
        if (value is not null)
        {
            Picked = null;
        }

        if (Editing is null)
        {
            ShowSelectionStyleAsync().FireAndForget();
        }
    }

    /// <summary>Khung phông chữ hiện kiểu của dòng đầu tiên đang chọn.</summary>
    private async Task ShowSelectionStyleAsync()
    {
        var selection = Selection;
        if (selection is null || SelectedTexts is not [var first, ..])
        {
            ShowStyle(_newTextStyle);
            Paragraph = NoParagraph;
            return;
        }

        var lines = (await ReadTextAsync(selection.Page)).Lines;
        if (ReferenceEquals(Selection, selection) && Editing is null && lines.MinBy(l => Math.Abs(l.X - first.Bounds.X) + Math.Abs(l.Y - first.Bounds.Y)) is { } line)
        {
            ShowStyle(line.Style);
            ShowParagraph(lines, line, selection.Page);
        }
    }

    private void ShowStyle(PdfTextStyle style)
    {
        _loadingStyle = true;
        if (!FontChoices.Contains(style.Family)) // danh sách dài: chỉ thay khi phông của chữ này chưa cài trong máy
        {
            FontChoices = [style.Family, .. engine.FontFamilies];
        }

        SizeChoices = CommonSizes.Contains(style.Size) ? CommonSizes : [.. CommonSizes.Append(style.Size).Order()];
        TextStyle = style;
        OnPropertyChanged(nameof(TextFamily)); // đổi danh sách làm ô chọn trống, kể cả khi kiểu chữ vẫn như cũ
        OnPropertyChanged(nameof(TextSize));
        _loadingStyle = false;
    }

    /// <summary>Cần đưa con trỏ về chỗ đang gõ trên trang.</summary>
    public event EventHandler? TextFocusRequested;

    /// <summary>Vừa rời một ô nhập trên thanh công cụ: gõ tiếp được ngay, không phải bấm lại vào trang.</summary>
    public void ReturnToText() => TextFocusRequested?.Invoke(this, EventArgs.Empty);

    /// <summary>Vừa đổi kiểu của chữ đang gõ.</summary>
    public event EventHandler? TextFormatted;

    /// <summary>Con trỏ hoặc phần bôi đen vừa đổi: khung phông chữ hiện kiểu ở đó, và đổi kiểu thì đổi đúng phần đó.</summary>
    public void MoveCaret(int start, int length)
    {
        if (Editing is { } editing)
        {
            editing.Selected = (start, length);
            ShowParagraph(editing);
            var style = editing.Draft.StyleAt(start, length);
            if (style != TextStyle)
            {
                ShowStyle(style);
            }
        }
    }

    /// <summary>Bấm chuột phải khi không gõ: chọn mục ở đó, nếu nó chưa nằm trong phần đang chọn. false là không có gì ở đó.</summary>
    public async Task<bool> SelectAtAsync(int page, double x, double y)
    {
        if (!CanSelect)
        {
            return false;
        }

        if (Selection is { } old && old.Page == page && old.Items.Any(i => i.IsAt(x, y)))
        {
            return true;
        }

        var item = await FindItemAsync(page, x, y);
        Selection = item is null ? null : new ItemSelection(page, [item]);
        if (item is not null)
        {
            await ShowSelectionStyleAsync(); // xong mới mở thanh định dạng, để nó hiện đúng phông
        }

        return item is not null;
    }

    // Đang gõ thì kiểu mới áp cho phần bôi đen, không bôi gì thì áp cho tất cả; đang chọn chữ thì áp ngay cho chữ đó; còn lại là kiểu của chữ sẽ gõ.
    partial void OnTextStyleChanged(PdfTextStyle? oldValue, PdfTextStyle newValue)
    {
        if (_loadingStyle || oldValue is null)
        {
            return;
        }

        if (Editing is { } editing)
        {
            editing.Draft.Format(Difference(oldValue, newValue), editing.Selected.Start, editing.Selected.Length);
            TextFormatted?.Invoke(this, EventArgs.Empty);
            return;
        }

        if (Picked is not null && CanEdit)
        {
            EditPickedAsync(Difference(oldValue, newValue)).FireAndForget(); // chữ trong ảnh: mở ô gõ đè với kiểu vừa chọn
        }
        else if (HasSelectedText && CanEdit)
        {
            var change = Difference(oldValue, newValue);
            RewriteSelectionAsync(l => new PdfTextRewrite(l.Text, change), ask: change.Size is not null).FireAndForget();
        }
        else
        {
            _newTextStyle = newValue;
        }
    }

    /// <param name="ask">Dòng dài quá lề thì hỏi; không thì tự thu nhỏ vừa đủ (đậm lên chỉ dài thêm chút ít).</param>
    private async Task RewriteSelectionAsync(Func<PdfTextLine, PdfTextRewrite> rewrite, bool ask)
    {
        await RunBusyAsync(async () =>
        {
            if (Document is not { } document || Selection is not { } selection || SelectedTexts is not { Count: > 0 } items || !CanEdit)
            {
                return;
            }

            var result = await document.RewriteTextAsync([selection.Page], items, (_, l) => rewrite(l), ask ? PdfTextFit.Ask : PdfTextFit.Shrink);
            if (result.Problem == PdfTextStatus.Overflow)
            {
                var choice = await AppNavigator.ChooseAsync("Dòng chữ quá dài", "Có dòng chữ vượt lề phải. Thu nhỏ chữ hay tự tách dòng?", "Thu nhỏ chữ", "Tách dòng", kind: MessageKind.LongText);
                if (choice is null)
                {
                    return;
                }

                result = await document.RewriteTextAsync([selection.Page], items, (_, l) => rewrite(l), choice.Value ? PdfTextFit.Shrink : PdfTextFit.Wrap);
            }

            ExplainFailed(result);
            if (result.Changed > 0)
            {
                AfterEdit(document, null);
                Selection = result.Items.Count == 0 ? null : new ItemSelection(selection.Page, result.Items);
            }
        }, "Không đổi được chữ");
        if (Editing is null)
        {
            await ShowSelectionStyleAsync(); // không đổi được thì khung phông chữ về đúng như chữ trên trang
        }
    }

    private void ExplainFailed(PdfRewriteResult result)
    {
        if (result.Failed > 0)
        {
            Toast.Warning($"Có {result.Failed} dòng không đổi được", result.Problem switch
            {
                PdfTextStatus.LegacyFont => "Dòng dùng font mã cũ (TCVN3 hoặc VNI) nên phần mềm chưa sửa được.",
                PdfTextStatus.MissingGlyph => $"Không font nào có ký tự “{result.Detail}”.",
                _ => "Nếu sửa thì nội dung khác trên trang sẽ bị ảnh hưởng, nên các dòng đó được giữ nguyên.",
            });
        }
    }

    [RelayCommand]
    private async Task ToggleBoldAsync()
    {
        await LearnPickedAsync();
        if (CanFormat)
        {
            TextBold = !TextBold;
        }
    }

    [RelayCommand]
    private async Task ToggleItalicAsync()
    {
        await LearnPickedAsync();
        if (CanFormat)
        {
            TextItalic = !TextItalic;
        }
    }

    [RelayCommand]
    private Task GrowFontAsync() => ResizeAsync(s => CommonSizes.FirstOrDefault(c => c > s + 0.05, s + 10));

    [RelayCommand]
    private Task ShrinkFontAsync() => ResizeAsync(s => CommonSizes.LastOrDefault(c => c < s - 0.05, Math.Max(1, s - 1)));

    // Các dòng đang chọn có cỡ khác nhau thì mỗi dòng tăng giảm từ cỡ của chính nó.
    private async Task ResizeAsync(Func<double, double> next)
    {
        await LearnPickedAsync();
        if (Editing is null && HasSelectedText)
        {
            await RewriteSelectionAsync(l => new PdfTextRewrite(l.Text, new PdfTextChange(Size: next(l.Style.Size))), ask: true);
            return;
        }

        if (CanFormat)
        {
            var style = TextStyle with { Size = next(TextStyle.Size) };
            SizeChoices = CommonSizes.Contains(style.Size) ? CommonSizes : [.. CommonSizes.Append(style.Size).Order()];
            TextStyle = style;
            OnPropertyChanged(nameof(TextSize));
        }
    }

    /// <summary>"upper", "lower", "title" hoặc "sentence".</summary>
    [RelayCommand]
    private Task ChangeCaseAsync(string mode) => NeedText() ? RewriteSelectionAsync(l => new PdfTextRewrite(PdfFormat.ChangeCase(l.Text, mode), PdfTextChange.None), ask: true) : Task.CompletedTask;

    private bool NeedText()
    {
        if (HasSelectedText && CanEdit && Editing is null)
        {
            return true;
        }

        Toast.Info("Chưa chọn chữ", "Bấm hoặc kéo khung để chọn dòng chữ trước.");
        return false;
    }

    // ---- Gạch chân, gạch ngang, tô sáng: PDF không có sẵn nên vẽ thêm nét dưới hoặc lên chữ ----

    [RelayCommand]
    private Task UnderlineAsync() => DecorateAsync(IsUnderline, Underline);

    [RelayCommand]
    private Task StrikeAsync() => DecorateAsync((s, t) => IsLine(s, t, StrikeAt(t)), t => LineAt(t, StrikeAt(t), TextStyle.Color));

    private PdfShape Underline(PdfRect text) => LineAt(text, UnderlineAt(text), TextStyle.Color);

    private static double UnderlineAt(PdfRect text) => text.Y + text.Height * 1.06 / LineShare;

    private static double StrikeAt(PdfRect text) => text.Y + text.Height * 0.68 / LineShare;

    private static bool IsUnderline(PdfRect shape, PdfRect text) => IsLine(shape, text, UnderlineAt(text));

    private static PdfShape LineAt(PdfRect text, double y, int color) =>
        new(PdfShapeKind.Line, [new PdfPoint(text.X, y), new PdfPoint(text.Right, y)]) { Stroke = color, Width = Math.Max(0.5, text.Height / LineShare * 0.06) };

    private static bool IsLine(PdfRect shape, PdfRect text, double y) =>
        shape.Height <= 8 && Math.Abs(shape.X - text.X) < 4 && Math.Abs(shape.Right - text.Right) < 4 && Math.Abs(shape.Y + shape.Height / 2 - y) < 1;

    /// <summary>Tô nền sau chữ đang chọn; null là bỏ tô.</summary>
    public Task HighlightAsync(int? color) => DecorateAsync(
        Picked is { Pick.IsUpright: var upright } ? (s, t) => IsInk(s, t, upright, touch: color is null) : (s, t) => Math.Abs(s.X - t.X) < 2 && Math.Abs(s.Y - t.Y) < 2 && Math.Abs(s.Right - t.Right) < 2 && Math.Abs(s.Bottom - t.Bottom) < 2,
        color is null ? null : t => PdfShape.Box(PdfShapeKind.Rectangle, t) with { Stroke = null, Fill = color, Multiply = true }, replace: true);

    /// <summary>Chưa có thì vẽ, có đủ rồi thì bỏ.</summary>
    /// <param name="replace">Luôn bỏ cái cũ rồi vẽ cái mới (đổi màu).</param>
    private Task DecorateAsync(Func<PdfRect, PdfRect, bool> isOld, Func<PdfRect, PdfShape>? create, bool replace = false) => !(Picked is not null && CanMark) && !NeedText() ? Task.CompletedTask : RunBusyAsync(async () =>
    {
        var (selection, picked) = (Selection, Picked);
        if (Document is not { } document || (picked?.Page ?? selection?.Page) is not { } page)
        {
            return;
        }

        var texts = picked is null ? SelectedTexts.Select(i => i.Bounds).Where(b => b.Width >= b.Height).ToList()
            : replace ? [.. picked.Pick.Bands] : picked.Pick.Turn == 0 ? [.. picked.Pick.Parts] : [];
        if (texts.Count == 0)
        {
            Toast.Info("Chưa làm được với chữ dọc", "Chỉ gạch chân và tô sáng được chữ nằm ngang.");
            return;
        }

        var shapes = (await ReadItemsAsync(page)).Where(i => i.Kind == PdfItemKind.Shape && (i.Filled || picked is null || !replace)).ToList();
        var old = shapes.Where(s => texts.Any(t => isOld(s.Bounds, t))).ToList();
        var missing = texts.Where(t => !old.Any(s => isOld(s.Bounds, t))).ToList();
        var add = create is null ? [] : replace ? texts : missing;
        var safe = true;
        if (old.Count > 0 && (replace || missing.Count == 0))
        {
            safe = await document.DeleteItemsAsync(page, old);
        }

        if (safe && add.Count > 0)
        {
            safe = await document.AddShapesAsync(page, [.. add.Select(create!)]);
        }

        if (!safe)
        {
            ExplainUnsafe();
        }

        AfterEdit(document, null);
        if (selection is not null)
        {
            await ReselectAsync(selection);
        }
        else if (!replace)
        {
            Picked = picked; // bấm lại để bỏ gạch; tô sáng thì thôi bôi, để thấy đúng màu vừa tô
        }
        else if (create is not null)
        {
            _marked = picked;
        }
    }, "Không gạch hoặc tô được chữ");

    /// <summary>Thêm bớt nét vẽ làm số thứ tự đối tượng đổi: chọn lại đúng các mục cũ theo vị trí.</summary>
    private async Task ReselectAsync(ItemSelection old)
    {
        var items = (await ReadItemsAsync(old.Page)).Where(i => old.Items.Any(o => o.Kind == i.Kind && Same(o.Bounds, i.Bounds))).ToList();
        Selection = items.Count == 0 ? null : new ItemSelection(old.Page, items);

        static bool Same(PdfRect a, PdfRect b) => Math.Abs(a.X - b.X) + Math.Abs(a.Y - b.Y) + Math.Abs(a.Right - b.Right) + Math.Abs(a.Bottom - b.Bottom) < 0.5;
    }

    // ---- Chổi định dạng ----

    [RelayCommand]
    private void CopyStyle()
    {
        if (NeedText())
        {
            _copiedStyle = TextStyle;
            Selection = null;
            Tool = EditorTool.Painter;
        }
    }

    public async Task PaintAsync(int page, double x, double y)
    {
        if (_copiedStyle is not { } style || IsBusy || await FindItemAsync(page, x, y) is not { Kind: PdfItemKind.Text } item)
        {
            return;
        }

        Tool = EditorTool.Select;
        Selection = new ItemSelection(page, [item]);
        await RewriteSelectionAsync(l => new PdfTextRewrite(l.Text, Difference(l.Style, style)), ask: true);
    }

    // ---- Chọn và căn chỉnh ----

    [RelayCommand]
    private async Task SelectAllAsync()
    {
        if (Organize != OrganizeMode.None && Document is { } document)
        {
            SelectedPages = [.. Enumerable.Range(0, document.Pages.Count)];
            return;
        }

        if (CanSelect && !IsBusy && await CommitTextAsync() && !await PickAllAsync() && await ReadItemsAsync(CurrentPage) is { Count: > 0 } items)
        {
            Tool = EditorTool.Select;
            Selection = new ItemSelection(CurrentPage, items);
        }
    }

    /// <summary>"left", "center", "right", "top", "middle", "bottom", "across", "down". Một mục thì căn theo trang, nhiều mục thì căn với nhau.</summary>
    [RelayCommand]
    private Task ArrangeAsync(string mode) => !CanCut ? Task.CompletedTask : RunBusyAsync(async () =>
    {
        if (Document is not { } document || Selection is not { } selection)
        {
            return;
        }

        if (mode is "across" or "down" && selection.Items.Count < 3)
        {
            Toast.Info("Chọn ít nhất 3 mục", "Dàn đều cần từ 3 mục trở lên. Giữ Ctrl và bấm để chọn thêm.");
            return;
        }

        var size = document.Pages[selection.Page];
        var area = selection.Bounds;
        if (selection.Items.Count == 1)
        {
            // Lề trang lấy theo chữ có sẵn.
            var left = (await ReadTextAsync(selection.Page)).Lines.Where(l => l.Width > l.Height).Select(l => l.X).DefaultIfEmpty(57).Min();
            var margin = Math.Clamp(left, 14, Math.Min(size.Width, size.Height) / 5);
            area = new PdfRect(margin, margin, size.Width - 2 * margin, size.Height - 2 * margin);
        }

        var places = PdfFormat.Arrange(selection.Items, area, mode);
        if (!await document.ArrangeItemsAsync(selection.Page, places))
        {
            ExplainUnsafe();
            return;
        }

        AfterEdit(document, null);
        Selection = selection with { Items = [.. places.Select(p => p.Item with { Bounds = p.To })] };
    }, "Không căn chỉnh được");

    [RelayCommand]
    private Task TurnItemsAsync() => !CanCut ? Task.CompletedTask : RunBusyAsync(async () =>
    {
        if (Document is not { } document || Selection is not { } selection)
        {
            return;
        }

        var objects = selection.Items.SelectMany(i => i.Objects).ToHashSet();
        if (!await document.RotateItemsAsync(selection.Page, selection.Items, 1))
        {
            ExplainUnsafe();
            return;
        }

        AfterEdit(document, null);
        var items = (await ReadItemsAsync(selection.Page)).Where(i => i.Objects.Any(objects.Contains)).ToList();
        Selection = items.Count == 0 ? null : new ItemSelection(selection.Page, items);
    }, "Không xoay được");
}
