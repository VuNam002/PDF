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

    /// <summary>
    /// Các chỗ khớp trong chữ đọc từ ảnh scan. Không khớp hẳn thì chấp nhận vài ký tự máy hay đọc nhầm vì trông giống nhau
    /// (QLDA thành 0LDA) hoặc bị tách thành nhiều nét (GPMB thành GPIWIB); càng dài càng cho sai nhiều hơn, dưới 6 ký tự thì phải khớp hẳn.
    /// </summary>
    public IReadOnlyList<(int At, int Length)> InScan(string line)
    {
        var exact = In(line).Select(at => (at, Length)).ToList();
        var (where, what) = (line, Pattern);
        if (exact.Count > 0 || what.Length < 6 || WholeWord && what.Trim().Length != what.Length)
        {
            return exact;
        }

        var allowed = AllowedSlip;
        for (var at = 0; at < where.Length; at++)
        {
            // Phải trùng đầu từ, để không khớp vào giữa một từ khác.
            if (at > 0 && IsWord(where, at - 1) && IsWord(what, 0))
            {
                continue;
            }

            var ends = Align(what, where, at, allowed).Where(e => !WholeWord || !IsWord(where, e.End)).ToList();
            if (ends.Count > 0)
            {
                var end = ends.MinBy(e => e.Cost).End;
                exact.Add((at, end - at));
                at = end - 1;
            }
        }

        return exact;
    }

    /// <summary>
    /// Các chỗ khớp khi không kể dấu cách, vì máy đọc ảnh hay dính hoặc tách từ (BT C10 thành BTC10).
    /// Phải trọn từ, có chữ cái và từ 5 ký tự, để "1 5" không thành 15.
    /// </summary>
    public IEnumerable<(int At, int Length)> InLoose(string line)
    {
        var what = string.Concat(Fold(Pattern).Where(c => !char.IsWhiteSpace(c)));
        if (what.Length < 5 || !what.Any(char.IsLetter))
        {
            yield break;
        }

        var where = Fold(line);
        var places = Enumerable.Range(0, where.Length).Where(i => !char.IsWhiteSpace(where[i])).ToArray();
        var tight = string.Concat(places.Select(i => where[i]));
        for (var at = tight.IndexOf(what, StringComparison.Ordinal); at >= 0; at = tight.IndexOf(what, at + 1, StringComparison.Ordinal))
        {
            var (start, end) = (places[at], places[at + what.Length - 1] + 1);
            if (!(IsWord(where, start) && IsWord(where, start - 1)) && !(IsWord(where, end) && IsWord(where, end - 1)))
            {
                yield return (start, end - start);
            }
        }
    }

    /// <summary>Tổng mức đọc nhầm chấp nhận được cho cả đoạn chữ cần tìm.</summary>
    public double AllowedSlip => Length < 6 ? 0 : Math.Max(Length * ScanSlip, Length >= 8 ? 0.7 : 0);

    /// <summary>Mức đọc nhầm khi coi từ <paramref name="seen"/> là <paramref name="want"/> và chỗ bắt đầu khớp; null là hai từ khác nhau.</summary>
    /// <param name="mayStart">Được phép chỉ khớp phần cuối của từ.</param>
    /// <param name="mayEnd">Được phép chỉ khớp phần đầu của từ.</param>
    public (double Cost, int At, int Length)? SlipOf(string want, string seen, bool mayStart, bool mayEnd)
    {
        (double Cost, int At, int Length)? best = null;
        for (var from = 0; from < seen.Length; from++)
        {
            // Dấu câu dính quanh từ thì bỏ qua; dính chữ khác thì chỉ được ở hai đầu đoạn cần tìm.
            if (seen[..from].Any(char.IsLetterOrDigit) && (!mayStart || IsWord(seen, from - 1)))
            {
                continue;
            }

            foreach (var (end, cost) in Align(want, seen, from, AllowedSlip))
            {
                var after = seen[end..];
                if ((!after.Any(char.IsLetterOrDigit) || mayEnd && !(WholeWord && char.IsLetterOrDigit(after[0]))) && (best is null || cost < best.Value.Cost))
                {
                    best = (cost, from, end - from);
                }
            }
        }

        return best;
    }

    /// <summary>Các cách khớp <paramref name="want"/> từ vị trí <paramref name="at"/>: hết ở đâu, đọc nhầm nhiều tới đâu.</summary>
    private List<(int End, double Cost)> Align(string want, string seen, int at, double allowed)
    {
        // costs[j]: mức nhầm ít nhất khi phần đầu của want ứng với j ký tự đầu của seen (tính từ at).
        var reach = Math.Min(seen.Length - at, want.Length + 4);
        var costs = new double[reach + 1];
        Array.Fill(costs, Different);
        costs[0] = 0;
        for (var i = 0; i < want.Length; i++)
        {
            var next = new double[reach + 1];
            Array.Fill(next, Different);
            for (var j = 0; j < reach; j++)
            {
                if (costs[j] > allowed)
                {
                    continue;
                }

                next[j + 1] = Math.Min(next[j + 1], costs[j] + Slip(want[i], seen, at + j));
                for (var run = 2; run <= 4 && j + run <= reach; run++)
                {
                    if (IsSplit(want[i], seen.AsSpan(at + j, run)))
                    {
                        next[j + run] = Math.Min(next[j + run], costs[j] + 0.5);
                    }
                }
            }

            // Mép chữ đậm thành một nét thừa (GPMB thành GPIMB).
            for (var j = 0; j < reach && i + 1 < want.Length; j++)
            {
                if (next[j] <= allowed && IsStray(want[i], seen[at + j], want[i + 1]))
                {
                    next[j + 1] = Math.Min(next[j + 1], next[j] + 0.35);
                }
            }

            costs = next;
            if (costs.Min() > allowed)
            {
                return [];
            }
        }

        return [.. costs.Select((cost, j) => (End: at + j, cost)).Where(e => e.cost <= allowed)];
    }

    // Chữ nhiều nét đứng ở phông hẹp hay bị đọc thành vài chữ: M thành IWI, N thành IV, K thành I<.
    private static bool IsSplit(char want, ReadOnlySpan<char> seen)
    {
        var parts = char.ToUpperInvariant(Bare(want)) switch
        {
            _ when char.IsLower(want) => want switch { 'm' => "rn", 'd' => "cl", 'u' => "ii", 'w' => "vv", _ => string.Empty },
            'M' or 'W' => "IWMVNL1|!/\\",
            'N' or 'H' or 'U' => "IVLJ1|!/\\-",
            'K' => "I<XCK|",
            'B' or 'D' or 'P' or 'R' or 'E' => "I3)O|" + char.ToUpperInvariant(Bare(want)),
            _ => string.Empty,
        };
        if (char.IsLower(want))
        {
            return seen.SequenceEqual(parts);
        }

        var letters = 0;
        foreach (var c in seen)
        {
            if (!parts.Contains(char.ToUpperInvariant(Bare(c))) || char.IsLower(c) && c != 'l')
            {
                return false;
            }

            letters += c is '-' or '/' or '\\' ? 0 : 1;
        }

        return letters >= 2 && (seen.Length < 4 || parts.Length > 8);
    }

    // Không áp dụng cạnh chữ số và số La Mã: "KM1" với "KM11", "Quyển II" với "Quyển III" là khác nhau.
    private static bool IsStray(char before, char seen, char after) =>
        seen is 'I' or 'l' or '|' or '!' && char.IsUpper(before) && char.IsUpper(after) && !"IVXLC".Contains(before) && !"IVXLC".Contains(after);

    private const double ScanSlip = 0.07;
    private const double Different = 1000; // hai chữ khác hẳn: không bao giờ coi là khớp, dù đoạn chữ dài

    // Các nhóm ký tự nét in giống nhau, nhất là ở phông chữ hẹp.
    private static readonly string[] Twins = ["O0QDUG(", "GB6C8E", "I1L|!", "S5$", "Z2", "AR", "MNW", "TI", "EF"];

    /// <summary>Đọc nhầm ký tự này thành ký tự kia thì nặng tới đâu; 0 là giống.</summary>
    private double Slip(char want, string line, int at)
    {
        var (a, b) = (want == '\u00A0' ? ' ' : want, line[at] == '\u00A0' ? ' ' : line[at]);
        if (a == b || !MatchCase && char.ToLowerInvariant(a) == char.ToLowerInvariant(b))
        {
            return 0;
        }

        // Không phân biệt hoa thường thì gõ chữ thường cũng được đoán như gõ chữ hoa, nếu trên trang đang là chữ hoa.
        a = !MatchCase && (char.IsUpper(b) || !char.IsLetter(b) && (at > 0 && char.IsUpper(line[at - 1]) || at + 1 < line.Length && char.IsUpper(line[at + 1]))) ? char.ToUpperInvariant(a) : a;
        var (x, y) = (char.ToUpperInvariant(Bare(a)), char.ToUpperInvariant(Bare(b)));
        if (x == y)
        {
            // Cùng chữ cái, khác dấu hoặc khác hoa thường. Với chữ thường và cụm ngắn thì dấu phân biệt người này với người kia nên phải đúng.
            return IgnoreAccents && (!MatchCase || char.IsUpper(a) == char.IsUpper(b)) ? 0 : char.IsUpper(a) && (Length >= 16 || Length >= 8 && IsToneSlip(a, char.ToUpperInvariant(b))) ? 0.35 : Different;
        }

        if (char.IsWhiteSpace(a))
        {
            return char.IsPunctuation(b) ? 0.35 : Different;
        }

        // Chữ số đọc thành chữ số khác là số khác, không đoán.
        return char.IsLower(a) || char.IsDigit(a) && char.IsDigit(b) ? Different
            : b == 'ñ' && x == 'A' || Twins.Any(t => t.Contains(x) && t.Contains(y)) ? 0.35 : Different;
    }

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

    // Ể đọc thành Ê, Ấ thành Ẩ: chữ hoa in nhỏ thì dấu thanh chồng trên mũ hay mất nét.
    private static bool IsToneSlip(char a, char b) => Marked(a) is { } mark && mark == Marked(b);

    private static char? Marked(char c) => c.ToString().Normalize(NormalizationForm.FormD) is { Length: >= 2 } parts && parts.FirstOrDefault(p => p is '\u0302' or '\u0306' or '\u031B') is not '\0' and var mark ? mark : null;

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

    /// <summary>Bỏ hết dấu, giữ hoa thường.</summary>
    public static string Plain(string text) => string.Concat(text.Select(Bare));

    private static char Bare(char c) => c switch
    {
        'đ' => 'd',
        'Đ' => 'D',
        < (char)0xC0 => c,
        _ when char.IsSurrogate(c) => c,
        _ => c.ToString().Normalize(NormalizationForm.FormD).FirstOrDefault(p => CharUnicodeInfo.GetUnicodeCategory(p) != UnicodeCategory.NonSpacingMark, c),
    };
}
