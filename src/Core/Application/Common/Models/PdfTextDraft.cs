namespace PdfTricc.Application.Common.Models;

/// <summary>Chỗ đang gõ và kiểu riêng của từng ký tự (null là giữ kiểu có sẵn). Không sửa tại chỗ, để hoàn tác quay lại được.</summary>
public sealed record PdfTextLook(PdfTextPlace Place, IReadOnlyList<PdfTextChange?> Marks)
{
    /// <summary>Kiểu đoạn vừa đổi; null là chưa đổi gì.</summary>
    public PdfParagraphFormat? Format { get; init; }
}

/// <summary>Chữ đang gõ, chưa ghi vào file: mỗi phần chữ có thể đổi kiểu riêng như trong Word.</summary>
public sealed class PdfTextDraft(PdfTextPlace place, string text)
{
    private IReadOnlyList<PdfTextStyle> _styles = [];

    public string Text { get; private set; } = text;

    public PdfTextLook Look { get; private set; } = new(place, new PdfTextChange?[text.Length]);

    public PdfTextPlace Place => Look.Place;

    public bool IsNew => Place.Lines.Count == 0;

    /// <summary>Dấu đầu dòng nằm rời trước đoạn; chỉ nhập vào chữ khi cần dời, đổi hoặc bỏ nó.</summary>
    public PdfTextLine? Marker { get; init; }

    public PdfList List => Place.Marker is null && Marker is not null ? PdfParagraph.ListOf(Marker.Text) : PdfParagraph.ListOf(Text);

    /// <summary>Các phần chữ có kiểu riêng, liền nhau cùng kiểu thì gộp lại.</summary>
    public IReadOnlyList<PdfTextSpan> Spans
    {
        get
        {
            var spans = new List<PdfTextSpan>();
            var marks = Look.Marks;
            for (var i = 0; i < marks.Count;)
            {
                var from = i;
                while (i < marks.Count && marks[i] == marks[from])
                {
                    i++;
                }

                if (marks[from] is { } change)
                {
                    spans.Add(new PdfTextSpan(from, i - from, change));
                }
            }

            return spans;
        }
    }

    /// <summary>Chữ trong ô gõ vừa đổi: phần không đổi giữ kiểu, chữ mới theo kiểu của chữ bị thay hoặc chữ đứng trước.</summary>
    public void Type(string text)
    {
        if (text == Text)
        {
            return;
        }

        var least = Math.Min(text.Length, Text.Length);
        var (head, tail) = (0, 0);
        while (head < least && text[head] == Text[head])
        {
            head++;
        }

        while (tail < least - head && text[^(tail + 1)] == Text[^(tail + 1)])
        {
            tail++;
        }

        var from = head < Text.Length - tail ? head : head > 0 ? head - 1 : 0;
        var added = text.Length - head - tail;
        List<T> Shift<T>(IReadOnlyList<T> old, T none) =>
            [.. old.Take(head), .. Enumerable.Repeat(from < old.Count ? old[from] : none, added), .. old.Skip(old.Count - tail)];

        if (_styles.Count > 0)
        {
            _styles = Shift(Padded(), _styles[^1]);
        }

        Look = Look with { Marks = Shift(Look.Marks, null) };
        Text = text;
    }

    /// <summary>Đổi kiểu phần chữ đang bôi đen; không bôi gì thì đổi tất cả.</summary>
    public void Format(PdfTextChange change, int start, int length)
    {
        var end = Math.Min(Text.Length, start + length);
        var all = length <= 0 || (start == 0 && end == Text.Length);
        if (all)
        {
            (start, end) = (0, Text.Length);
        }

        if (all && IsNew)
        {
            // Chữ mới: đổi luôn kiểu gốc, chữ gõ sau cũng theo.
            Look = Look with { Place = Place with { Style = Restyle(Place.Style, change) }, Marks = [.. Look.Marks.Select(m => m?.Then(change))] };
        }
        else
        {
            Look = Look with { Marks = [.. Look.Marks.Select((m, i) => i >= start && i < end ? (m ?? PdfTextChange.None).Then(change) : m)] };
        }

        if (_styles.Count > 0)
        {
            _styles = [.. Padded().Select((s, i) => i >= start && i < end ? Restyle(s, change) : s)];
        }
    }

    /// <summary>Đổi kiểu của cả đoạn. Dấu đầu dòng là chữ thật nên <see cref="Text"/> đổi theo.</summary>
    /// <param name="number">Số thứ tự nếu là đánh số.</param>
    public void Arrange(PdfParagraphFormat change, int number)
    {
        if (Marker is not null && Place.Marker is null && (change.Align is not null || change.List is not null))
        {
            Replace(0, Marker.Text.Trim() + ' ');
            Look = Look with { Place = Place with { Marker = Marker } };
        }

        if (change.List is { } list)
        {
            Replace(PdfParagraph.MarkerLength(Text), PdfParagraph.MarkerFor(list, number));
        }

        Look = Look with { Format = (Look.Format ?? new PdfParagraphFormat()).Then(change) };

        void Replace(int length, string head)
        {
            var mark = Look.Marks.Skip(length).FirstOrDefault();
            Look = Look with { Marks = [.. Enumerable.Repeat(mark, head.Length), .. Look.Marks.Skip(length)] };
            Text = head + Text[length..];
            _styles = [];
        }
    }

    public void Restore(string text, PdfTextLook look)
    {
        (Text, Look) = (text, look);
        _styles = [];
    }

    /// <summary>Kiểu thật của từng ký tự, biết được sau khi vẽ.</summary>
    public void Learn(IReadOnlyList<PdfTextStyle> styles) => _styles = styles;

    /// <summary>Kiểu để hiện ở khung phông chữ: chữ đầu của phần bôi đen, hoặc chữ ngay trước con trỏ.</summary>
    public PdfTextStyle StyleAt(int start, int length)
    {
        var at = Math.Clamp(length > 0 ? start : start - 1, 0, Math.Max(0, Text.Length - 1));
        return _styles.Count > 0 ? _styles[Math.Min(at, _styles.Count - 1)]
            : Restyle(IsNew ? Place.Style : Place.Lines[0].Style, at < Look.Marks.Count ? Look.Marks[at] ?? PdfTextChange.None : PdfTextChange.None);
    }

    // Dấu cách ở cuối không được vẽ nên không có kiểu.
    private List<PdfTextStyle> Padded() => [.. _styles.Take(Text.Length), .. Enumerable.Repeat(_styles[^1], Math.Max(0, Text.Length - _styles.Count))];

    private static PdfTextStyle Restyle(PdfTextStyle style, PdfTextChange change) => new(
        change.Family ?? style.Family, change.Size ?? style.Size, change.Bold ?? style.Bold, change.Italic ?? style.Italic, change.Color ?? style.Color);
}
