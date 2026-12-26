namespace PdfTricc.Application.Common.Models;

/// <summary>
/// Hoàn tác trong ô gõ chữ, lùi từng từ. Không dùng hoàn tác có sẵn của Windows
/// vì bấm Ctrl+Z ngay sau khi bộ gõ tiếng Việt ghép xong một từ thì nó làm mất ký tự.
/// </summary>
/// <param name="look">Kiểu chữ đi kèm, để đổi phông, màu cũng lùi được.</param>
public sealed class TypingHistory(string text, PdfTextLook? look = null)
{
    private const long Pause = 800; // mili giây ngừng gõ thì tính là bước mới

    private readonly Stack<(string Text, PdfTextLook? Look)> _undo = [];
    private readonly Stack<(string Text, PdfTextLook? Look)> _redo = [];
    private long _changedAt = long.MinValue / 2;

    public string Text { get; private set; } = text;

    public PdfTextLook? Look { get; private set; } = look;

    /// <summary>Chữ trong ô vừa đổi. Gõ liền một từ thì gộp thành một bước.</summary>
    public void Change(string text, long now, PdfTextLook? look = null)
    {
        if (text == Text)
        {
            if (!ReferenceEquals(look, Look))
            {
                _undo.Push((Text, Look));
                _redo.Clear();
                _changedAt = long.MinValue / 2;
                Look = look;
            }

            return;
        }

        var at = CaretAfter(text, Text);
        var longer = text.Length - Text.Length;
        var newWord = longer > 0 && text[Math.Max(0, at - longer)..at].Any(char.IsWhiteSpace);
        var arranged = look?.Format != Look?.Format; // thêm bớt dấu đầu dòng luôn là một bước riêng
        if (arranged || _undo.Count == 0 || now - _changedAt > Pause || newWord || Math.Abs(longer) > 12)
        {
            _undo.Push((Text, Look));
        }

        _redo.Clear();
        _changedAt = arranged ? long.MinValue / 2 : now;
        (Text, Look) = (text, look);
    }

    /// <summary>Chữ và chỗ con trỏ sau khi lùi một bước, null nếu đã về lúc đầu.</summary>
    public (string Text, int Caret)? Undo() => Step(_undo, _redo);

    public (string Text, int Caret)? Redo() => Step(_redo, _undo);

    private (string Text, int Caret)? Step(Stack<(string Text, PdfTextLook? Look)> from, Stack<(string Text, PdfTextLook? Look)> to)
    {
        if (!from.TryPop(out var next))
        {
            return null;
        }

        to.Push((Text, Look));
        _changedAt = long.MinValue / 2;
        var caret = CaretAfter(next.Text, Text);
        (Text, Look) = next;
        return (Text, caret);
    }

    // Con trỏ nằm ngay sau chỗ vừa đổi.
    private static int CaretAfter(string now, string before)
    {
        var same = 0;
        while (same < Math.Min(now.Length, before.Length) && now[^(same + 1)] == before[^(same + 1)])
        {
            same++;
        }

        return now.Length - same;
    }
}
