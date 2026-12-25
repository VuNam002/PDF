using System.Globalization;
using System.Text;

namespace PdfTricc.Application.Common.Models;

/// <summary>Điều kiện tìm chữ. Bỏ qua dấu thì "hop dong" tìm ra "Hợp đồng".</summary>
public sealed record PdfFind(string Text, bool MatchCase = false, bool WholeWord = false, bool IgnoreAccents = false)
{
    /// <summary>Các chỗ khớp, không chồng lên nhau.</summary>
    public IEnumerable<int> In(string line)
    {
        // Mỗi ký tự đổi ra đúng một ký tự nên vị trí tìm được vẫn đúng với chữ gốc.
        var (where, what) = (Fold(line), Fold(Pattern));
        for (var at = what.Length == 0 ? -1 : where.IndexOf(what, StringComparison.Ordinal); at >= 0;)
        {
            var hit = !WholeWord || (!IsWord(where, at - 1) && !IsWord(where, at + what.Length));
            if (hit)
            {
                yield return at;
            }

            at = where.IndexOf(what, at + (hit ? what.Length : 1), StringComparison.Ordinal);
        }
    }

    public int Length => Pattern.Length;

    /// <summary>Thay mọi chỗ khớp, hoặc chỉ chỗ ở <paramref name="only"/>.</summary>
    public string Replace(string line, string by, int? only = null)
    {
        var result = new StringBuilder();
        var from = 0;
        foreach (var at in In(line).Where(at => only is null || at == only))
        {
            result.Append(line, from, at - from).Append(by);
            from = at + Length;
        }

        return result.Append(line, from, line.Length - from).ToString();
    }

    private string Pattern => Text.Normalize(NormalizationForm.FormC);

    private static bool IsWord(string text, int at) => at >= 0 && at < text.Length && char.IsLetterOrDigit(text[at]);

    private string Fold(string text) => string.Create(text.Length, text, (to, from) =>
    {
        for (var i = 0; i < from.Length; i++)
        {
            var c = from[i] == '\u00A0' ? ' ' : from[i];
            c = MatchCase ? c : char.ToLowerInvariant(c);
            to[i] = IgnoreAccents ? Bare(c) : c;
        }
    });

    private static char Bare(char c) => c switch
    {
        'đ' => 'd',
        'Đ' => 'D',
        < (char)0xC0 => c,
        _ when char.IsSurrogate(c) => c,
        _ => c.ToString().Normalize(NormalizationForm.FormD).FirstOrDefault(p => CharUnicodeInfo.GetUnicodeCategory(p) != UnicodeCategory.NonSpacingMark, c),
    };
}
