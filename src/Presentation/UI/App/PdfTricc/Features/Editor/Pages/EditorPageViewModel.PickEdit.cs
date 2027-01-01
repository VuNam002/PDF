using System.Text.Json;
using PdfTricc.Application.Common.Interfaces;
using PdfTricc.Application.Common.Models;

namespace PdfTricc.Features.Editor.Pages;

/// <summary>Phần còn lại của dòng, chụp nguyên hình để dời theo trong lúc gõ.</summary>
/// <param name="After">Chữ cũ hết ở đây; chữ mới hết chỗ nào thì hình dời theo bấy nhiêu.</param>
public sealed record PickTail(PdfPicture Picture, double After);

/// <summary>Sửa chữ đang bôi trên trang scan: che chữ cũ rồi gõ đè ngay tại chỗ, điền sẵn chữ cũ cùng phông, cỡ, màu dò theo nét trên ảnh.</summary>
public sealed partial class EditorPageViewModel
{
    private sealed record PickPlan(PdfTextPlace Place, string Text, PdfAlign Align, PickTail? Tail, Laid? Laid);

    private const int SampleLength = 20; // dài hơn thì so nét chậm và tốn bộ nhớ mà không chắc thêm

    private (PickedText Picked, Task<(PickPlan? Plan, string Problem)> Work)? _pickPlan;
    private (TextEditSession Session, Laid Laid)? _tailEdit; // số đo của chỗ đang gõ giữa dòng
    private PickedText? _marked; // chữ vừa tô sáng: bấm chuột phải vào đó là bôi lại đúng phần ấy

    /// <summary>Bấm chuột phải: giữ phần đang bôi, hoặc bôi lại chỗ đã tô sáng, hoặc từ nằm dưới con trỏ. false là ở đó không có chữ trong ảnh.</summary>
    public async Task<bool> PickAtAsync(int page, double x, double y)
    {
        if (!CanSelect || IsBusy)
        {
            return false;
        }

        if (Picked?.IsAt(page, x, y) == true)
        {
            return true;
        }

        if (_marked?.IsAt(page, x, y) == true)
        {
            Picked = _marked;
            return true;
        }

        var item = await FindItemAsync(page, x, y);
        if (item is not null and not { Kind: PdfItemKind.Shape, Filled: true })
        {
            return false;
        }

        var ink = await ReadInkAsync(page);
        var pick = item is not null ? ink.Under(item.Bounds)
            : ink.At(x, y) is { } spot && ink.WordAt(spot, x, y) is var (from, to) ? ink.Pick(from, to) : null;
        if (pick is null)
        {
            return false;
        }

        Picked = new PickedText(page, pick);
        return true;
    }

    /// <summary>Dò phông và cỡ của chữ đang bôi để khung phông chữ hiện đúng. Chạy ngầm, không khoá màn hình.</summary>
    public async Task LearnPickedAsync()
    {
        if (Picked is not { } picked || !CanEdit || Editing is not null || Document is not { } document)
        {
            return;
        }

        try
        {
            if ((await PlanOnceAsync(document, picked)).Plan is { } plan && ReferenceEquals(Picked, picked) && Editing is null)
            {
                ShowStyle(plan.Place.Style);
            }
        }
        catch (Exception)
        {
            // Chỉ để hiện trước kiểu chữ; lúc bấm sửa mà vẫn lỗi thì báo ở đó.
        }
    }

    /// <summary>Mở ô gõ đè lên chữ đang bôi.</summary>
    /// <param name="change">Kiểu vừa chọn ở khung phông chữ, áp luôn cho chữ đó.</param>
    public async Task EditPickedAsync(PdfTextChange? change = null)
    {
        if (!CanEdit || IsBusy || Editing is not null || Picked is not { } picked || await PlanPickedAsync(picked) is not { } plan
            || !ReferenceEquals(Picked, picked) || Editing is not null)
        {
            return;
        }

        var draft = new PdfTextDraft(plan.Place, plan.Text);
        if (plan.Align != PdfAlign.Left)
        {
            draft.Arrange(new PdfParagraphFormat(Align: plan.Align), 1);
        }

        var original = (plan.Text, draft.Look);
        if (change is not null)
        {
            draft.Format(change, 0, 0);
        }

        var session = new TextEditSession(picked.Page, draft, plan.Place.X, plan.Place.Baseline) { Original = original, Tail = plan.Tail };
        _tailEdit = plan is { Tail: not null, Laid: { } laid } ? (session, laid) : null;
        Picked = null;
        Begin(session, draft.Place.Style);
    }

    [RelayCommand]
    private Task EditPickedTextAsync() => EditPickedAsync();

    private async Task<PickPlan?> PlanPickedAsync(PickedText picked)
    {
        var (plan, problem) = ((PickPlan?)null, string.Empty);
        await RunBusyAsync(async () =>
        {
            if (Document is { } document)
            {
                (plan, problem) = await PlanOnceAsync(document, picked);
            }
        }, "Không sửa được chữ này");
        if (problem.Length > 0)
        {
            Toast.Info("Chưa sửa được phần đang bôi", problem);
        }

        return plan;
    }

    /// <summary>Mở menu đã dò rồi thì lúc bấm sửa lấy luôn kết quả đó, kể cả khi nó còn đang chạy.</summary>
    private Task<(PickPlan? Plan, string Problem)> PlanOnceAsync(IPdfDocument document, PickedText picked)
    {
        if (_pickPlan is var (known, work) && ReferenceEquals(known, picked) && !work.IsFaulted)
        {
            return work;
        }

        work = PlanPickedAsync(document, picked);
        _pickPlan = (picked, work);
        return work;
    }

    private async Task<(PickPlan? Plan, string Problem)> PlanPickedAsync(IPdfDocument document, PickedText picked)
    {
        if (picked.Pick.Turn != 0)
        {
            return (null, "Mới sửa được chữ nằm ngang.");
        }

        var ink = await ReadInkAsync(picked.Page);
        if (ink.Words(picked.Pick) is not { } words)
        {
            return (null, "Hãy bôi trọn ít nhất một từ.");
        }

        var rows = ink.Rows(words);
        rows = rows.Count > 1 ? ink.Rows(ink.Touching(words)) : rows;
        rows = [ink.WithoutMarker(rows[0]), .. rows.Skip(1)];
        if (rows.Any(r => r.Parts.Count > 1))
        {
            return (null, rows.Count > 1 ? "Mỗi lần chỉ sửa được một đoạn văn hoặc một ô của bảng. Hãy bôi ít lại." : "Phần đang bôi nằm ở nhiều ô. Hãy bôi trong một ô.");
        }

        var right = rows.Max(r => r.Parts[0].Right);
        for (var i = 1; i < rows.Count; i++)
        {
            // Dòng trên còn đủ chỗ cho từ đầu của dòng dưới mà vẫn xuống dòng: đoạn khác rồi, gộp lại thì vỡ bố cục.
            var (above, below) = (rows[i - 1].Parts[0], rows[i].Parts[0]);
            var first = rows[i].Text.Split(' ')[0].Length * below.Width / Math.Max(1, rows[i].Text.Length);
            if (right - above.Right > first + 0.6 * below.Height)
            {
                return (null, "Phần đang bôi gồm nhiều đoạn. Hãy bôi trong một đoạn rồi sửa.");
            }
        }

        var all = ink.Lines.Select((l, i) => new PdfTextLine(i, l.Text, l.Bounds.X, l.Bounds.Y, l.Bounds.Width, l.Bounds.Height, _newTextStyle) { Turn = l.Turn }).ToList();
        return (rows.Count == 1 ? await PlanRowAsync(document, picked.Page, ink, rows[0], all) : await PlanRowsAsync(document, picked.Page, ink, rows, all), string.Empty);
    }

    private static Spot PickSpot(IPdfDocument document, int page, PdfInkPick pick, IReadOnlyList<PdfTextLine> all)
    {
        var (first, last, part) = (all[pick.From.Line], all[pick.To.Line], pick.Parts[0]);
        var (row, middle) = (WholeRow(first, all), first.Y + first.Height / 2);
        if (row.SkipWhile(l => l != last).Skip(1).FirstOrDefault() is { } next && next.X < part.Right && next.X > part.X + 0.5 * part.Width)
        {
            part = part with { Width = next.X - part.X };
        }

        var rowEnd = row.Max(l => l.X + l.Width);
        var hasTail = last.Text[pick.To.At..].Trim().Length > 0 || (row.Contains(last) && row[^1] != last);
        var limit = all.Where(l => !row.Contains(l) && l.X >= part.Right && l.Y < middle && l.Y + l.Height > middle).Select(l => l.X - 2).Append(document.Pages[page].Width - 14).Min();
        var isWhole = !hasTail && first == row[0] && first.Text[..pick.From.At].Trim().Length == 0;
        var centered = isWhole && all.Any(l => l != first && Math.Abs(l.Y - first.Y) < 10 * first.Height && Math.Abs(l.X + l.Width / 2 - part.X - part.Width / 2) < 0.5 * first.Height && Math.Abs(l.X - part.X) > first.Height)
            && !all.Any(l => !row.Contains(l) && Math.Abs(l.Y - first.Y) < 4 * first.Height && Math.Abs(l.X - part.X) < 0.3 * first.Height); // thẳng lề trái với dòng gần đó thì không phải căn giữa
        return new Spot(page, new PdfRect(part.X, first.Y, part.Width, first.Height), limit - part.X, pick.Text, 0, pick.Text.Length, true, pick.Text, centered)
        {
            Old = pick.Text,
            New = pick.Text,
            Tail = hasTail ? (row[0].Id, rowEnd, Math.Max(rowEnd, limit - 0.4 * first.Height), 1) : null,
        };
    }

    /// <param name="face">Kiểu đã biết; null là so với mọi kiểu.</param>
    private async Task<Laid?> LayPickAsync(IPdfDocument document, Spot spot, PdfTextStyle? face = null)
    {
        using var options = JsonSerializer.SerializeToDocument(face is null ? [] : new Dictionary<string, object> { ["font"] = face.Family, ["bold"] = face.Bold, ["italic"] = face.Italic });
        return (await LayCoversAsync(document, [spot], string.Empty, options.RootElement, null, CancellationToken.None, []))[0];
    }

    /// <summary>Vài từ đầu của một dòng, đủ để biết kiểu chữ; null là dòng đã ngắn sẵn.</summary>
    private static PdfInkPick? Sample(PdfInk ink, PdfInkPick row)
    {
        var text = ink.Lines[row.From.Line].Text;
        var end = row.From.Line == row.To.Line ? row.To.At : text.Length;
        if (end - row.From.At <= SampleLength)
        {
            return row.From.Line == row.To.Line ? null : ink.Pick(row.From, new PdfInkSpot(row.From.Line, end));
        }

        var cut = text.LastIndexOf(' ', row.From.At + SampleLength);
        cut = cut > row.From.At ? cut : text.IndexOf(' ', row.From.At);
        return cut > row.From.At && cut < end ? ink.Pick(row.From, new PdfInkSpot(row.From.Line, cut)) : null;
    }

    // Ảnh mờ quá không dò được nét: lấy phông dùng gần nhất, cỡ theo chiều cao dòng.
    private PdfTextStyle Guess(Spot spot) => _newTextStyle with { Size = Math.Round(spot.Size, 1), Bold = false, Italic = false, Color = 0, Stretch = 1 };

    private async Task<PickPlan> PlanRowAsync(IPdfDocument document, int page, PdfInk ink, PdfInkPick pick, IReadOnlyList<PdfTextLine> all)
    {
        var spot = PickSpot(document, page, pick, all);
        var face = Sample(ink, pick) is { } sample ? (await LayPickAsync(document, PickSpot(document, page, sample, all) with { Centered = false }))?.Cover.Style : null;
        if (await LayPickAsync(document, spot, face) is not { } laid)
        {
            return new PickPlan(new PdfTextPlace([], spot.Box.X, spot.Baseline, Guess(spot), spot.Box) { Frame = new PdfTextFrame(spot.Box.X, spot.Tail is null ? spot.Box.X + spot.Room : spot.Box.Right, 0, 1) }, pick.Text, PdfAlign.Left, null, null);
        }

        (spot, var cover) = (laid.Spot, laid.Cover);
        if (face is not null && spot.Tail is null)
        {
            cover = cover with { Style = cover.Style with { Size = face.Size, Stretch = face.Stretch } }; // dòng căn đều hai bên rộng ra là do dấu cách, không phải do chữ
        }

        if (spot.Tail is { } tail)
        {
            var after = spot.Box.Right - (SideGap - 0.01) * spot.Size;
            var from = cover.Area.Right - 0.3; // như MoveLine
            var strip = new PdfRect(from, spot.Baseline - 0.95 * spot.Size, Math.Max(2, tail.End + 2 - from), 1.3 * spot.Size).FitInside(document.Pages[page]);
            var picture = await document.CaptureAsync(page, strip, InkDpi);
            var place = new PdfTextPlace([], cover.X, cover.Y, cover.Style, cover.Area.Union(strip)) { Frame = new PdfTextFrame(cover.X, 3 * document.Pages[page].Width, 0, 1) };
            return new PickPlan(place, pick.Text, PdfAlign.Left, new PickTail(picture, after), laid);
        }

        var (left, right) = (cover.X, Math.Max(cover.Area.Right, cover.X + spot.Room));
        if (spot.Centered)
        {
            var middle = spot.Box.X + spot.Box.Width / 2;
            var half = Math.Max(spot.Box.Width / 2 + 2, Math.Min(middle - 14, spot.Room - spot.Box.Width / 2));
            (left, right) = (middle - half, middle + half);
        }

        return new PickPlan(new PdfTextPlace([], left, cover.Y, cover.Style, cover.Area) { Frame = new PdfTextFrame(left, right, 0, 1) }, pick.Text, spot.Centered ? PdfAlign.Center : PdfAlign.Left, null, null);
    }

    /// <summary>Nhiều dòng của một đoạn: gõ thì chữ dồn qua các dòng, giữ lề và khoảng cách dòng cũ.</summary>
    private async Task<PickPlan> PlanRowsAsync(IPdfDocument document, int page, PdfInk ink, IReadOnlyList<PdfInkPick> rows, IReadOnlyList<PdfTextLine> all)
    {
        // Chỉ đo dòng đầu và dòng cuối để biết chỗ đặt và khoảng cách dòng.
        Spot At(PdfInkPick row) => PickSpot(document, page, Sample(ink, row) ?? row, all) with { Centered = false };
        var (head, foot) = (At(rows[0]), At(rows[^1]));
        var first = await LayPickAsync(document, head);
        var last = await LayPickAsync(document, foot, first?.Cover.Style);
        var style = first?.Cover.Style ?? last?.Cover.Style ?? Guess(head);
        var (start, end) = (first?.Cover.Y ?? head.Baseline, last?.Cover.Y ?? foot.Baseline);
        var boxes = rows.Select(r => r.Parts[0]).ToList();

        // Vùng che phải đo theo cả dòng: vài từ đầu có khi không có dấu cao hay chân chữ g, y, đo theo đó thì sót nét cũ.
        await using var sheet = await engine.CreateAsync("nhap.pdf");
        async Task<PdfRect> InkOf(PdfInkPick row, double baseline) =>
            (await TightenAsync(document, sheet, PickSpot(document, page, row, all) with { Tail = null })).Ink ?? new PdfRect(row.Parts[0].X, baseline - 1.05 * style.Size, row.Parts[0].Width, 1.35 * style.Size);
        var (upper, lower) = (await InkOf(rows[0], start), await InkOf(rows[^1], end));
        var edge = 0.15 * style.Size;
        var (left, right) = (Math.Min(boxes.Min(b => b.X), Math.Min(upper.X, lower.X)) - edge, Math.Max(boxes.Max(b => b.Right), Math.Max(upper.Right, lower.Right)) + edge);
        var (top, bottom) = (upper.Y, lower.Bottom);
        var body = rows.Skip(1).Select(r => r.Parts[0].X).Order().ElementAt((rows.Count - 1) / 2);
        var isFlush = rows.Count > 2 && rows.SkipLast(1).All(r => right - edge - r.Parts[0].Right < 0.5 * style.Size);
        var leading = (end - start) / (rows.Count - 1);
        var frame = new PdfTextFrame(body, right, leading, rows.Count) { Size = style.Size };
        var place = new PdfTextPlace([], first?.Cover.X ?? boxes[0].X, start, style, new PdfRect(left, top, right - left, bottom - top).FitInside(document.Pages[page])) { Frame = frame };
        return new PickPlan(place, string.Join(' ', rows.Select(r => r.Text)), isFlush ? PdfAlign.Justify : PdfAlign.Left, null, null);
    }

    /// <summary>Ghi chữ mới và dời phần còn lại của dòng theo nó.</summary>
    private async Task<PdfTextResult> WriteTailAsync(IPdfDocument document, TextEditSession editing, double after)
    {
        if (_tailEdit is not var (session, laid) || !ReferenceEquals(session, editing))
        {
            return new PdfTextResult(PdfTextStatus.Unsafe);
        }

        var (draft, place, style) = (editing.Draft, editing.Draft.Place, editing.Draft.Place.Style);
        var text = draft.Text.TrimEnd();
        var (texts, width) = (new List<PdfPatchText>(), 0.0);
        if (text.Trim().Length > 0)
        {
            if (await document.PreviewTextAsync(editing.Page, place, text, draft.Spans, 600) is not { Carets: { Count: > 1 } carets })
            {
                return new PdfTextResult(PdfTextStatus.Unsafe);
            }

            width = carets[^1].X - place.X;
            PdfTextChange? ChangeAt(int i) => draft.Spans.FirstOrDefault(s => i >= s.Start && i < s.Start + s.Length)?.Change;
            for (int from = 0, to; from < text.Length; from = to)
            {
                for (to = from + 1; to < text.Length && ChangeAt(to) == ChangeAt(from); to++)
                {
                }

                var start = from;
                while (start < to && char.IsWhiteSpace(text[start]))
                {
                    start++;
                }

                if (start < to)
                {
                    texts.Add(new PdfPatchText(carets[Math.Min(start, carets.Count - 1)].X, place.Baseline, text[start..to], style.With(ChangeAt(from) ?? PdfTextChange.None)));
                }
            }
        }

        if (width > laid.Spot.Room && laid.Spot.Room > 0)
        {
            // Hết chỗ dời: thu hẹp chữ trước, chưa đủ mới thu nhỏ.
            var fit = laid.Spot.Room / width;
            var squeeze = Math.Max(0.8, fit);
            var shrink = Math.Max(0.5, fit / squeeze);
            texts = texts.ConvertAll(t => t with { X = place.X + (t.X - place.X) * squeeze * shrink, Style = t.Style with { Stretch = t.Style.Stretch * squeeze, Size = t.Style.Size * shrink } });
            width *= squeeze * shrink;
            Toast.Info("Chữ được thu lại cho vừa", "Dòng không còn chỗ để dời phần chữ phía sau.");
        }

        var gap = text.Length == 0 ? 0.25 * style.Size : 0; // xoá hẳn chữ thì bỏ luôn một dấu cách
        var moved = laid with { Texts = texts, Shift = place.X + width - after - gap };
        var cover = await Task.Run(() => MoveLine([moved]));
        return (await document.CoverAsync([cover]))[0];
    }
}
