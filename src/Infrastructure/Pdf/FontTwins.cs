using static PdfTricc.Infrastructure.Pdf.PdfiumNative;

namespace PdfTricc.Infrastructure.Pdf;

/// <summary>
/// LaTeX hay nhúng một phông thành nhiều bản khác bảng mã mà cùng tên (ABCDEF+LMRoman10-Regular). PDFium phân biệt phông theo tên khi ghi
/// lại trang, nên chữ của bản này bị ghi bằng bản kia: sai chữ, dồn cục. PDFium còn bỏ phần ABCDEF+ trước khi so, nên với bản trùng phải đổi cả
/// dấu + để phần đầu được giữ lại: AAAAAB_LMRoman10-Regular. Phông đã nhúng nên tên không ảnh hưởng tới hình chữ.
/// </summary>
internal static class FontTwins
{
    private const int TagLength = 6;
    private const int MaxDictionary = 4096;
    private const string Composite = "Type0";

    /// <summary>Nội dung file với tên phông đã tách; null là không có phông nào trùng tên.</summary>
    public static byte[]? Separate(IntPtr document, int size)
    {
        using var buffer = new MemoryStream(size);
        PdfiumWriter.WriteDocument(document, buffer); // PDFium ghi mọi từ điển ra dạng không nén
        var data = buffer.GetBuffer().AsSpan(0, (int)buffer.Length);
        var known = new HashSet<string>();
        var changed = false;
        var next = 0;
        for (var at = 0; data[at..].IndexOf("/BaseFont"u8) is >= 0 and var found;)
        {
            at += found + "/BaseFont"u8.Length;
            var name = at;
            while (name < data.Length && data[name] is (byte)' ' or (byte)'\r' or (byte)'\n')
            {
                name++;
            }

            if (Name(data, name) is not { } full || !HasTag(full) || Kind(data, at) is not { } kind || known.Add(kind + Compared(kind, full)))
            {
                continue;
            }

            var mark = kind == Composite ? '+' : '_';
            string other;
            do
            {
                other = Tag(next++) + mark + full[(TagLength + 1)..];
            }
            while (!known.Add(kind + other));

            for (var i = 0; i <= TagLength; i++)
            {
                data[name + 1 + i] = (byte)other[i];
            }

            changed = true;
        }

        return changed ? data.ToArray() : null;
    }

    private static string? Name(ReadOnlySpan<byte> data, int at)
    {
        if (at >= data.Length || data[at] != '/')
        {
            return null;
        }

        var name = data[(at + 1)..Math.Min(data.Length, at + 200)];
        var end = name.IndexOfAny(" /<>[]()\r\n"u8);
        return end < 0 ? null : System.Text.Encoding.Latin1.GetString(name[..end]);
    }

    /// <summary>Phần tên PDFium dùng để so.</summary>
    private static string Compared(string kind, string name) => kind == Composite || name[TagLength] == '_' ? name : name[(TagLength + 1)..];

    private static bool HasTag(string name) => name.Length > TagLength + 1 && name[TagLength] is '+' or '_' && name.AsSpan(0, TagLength).IndexOfAnyExceptInRange('A', 'Z') < 0;

    /// <summary>Loại phông của từ điển chứa vị trí này; null nếu là phần con của phông ghép (vốn cùng tên với phông mẹ).</summary>
    private static string? Kind(ReadOnlySpan<byte> data, int at)
    {
        var depth = 0;
        var start = at - 1;
        for (; start > Math.Max(0, at - MaxDictionary); start--)
        {
            if (data[start] == '<' && data[start - 1] == '<')
            {
                if (depth-- == 0)
                {
                    break;
                }

                start--;
            }
            else if (data[start] == '>' && data[start - 1] == '>')
            {
                depth++;
                start--;
            }
        }

        var dictionary = data[start..Math.Min(data.Length, at + MaxDictionary)];
        var end = dictionary.IndexOf("endobj"u8);
        dictionary = end < 0 ? dictionary : dictionary[..end];
        foreach (var kind in (string[])[Composite, "Type1", "TrueType", "MMType1"])
        {
            if (dictionary.IndexOf(System.Text.Encoding.ASCII.GetBytes("/Subtype/" + kind)) >= 0 || dictionary.IndexOf(System.Text.Encoding.ASCII.GetBytes("/Subtype /" + kind)) >= 0)
            {
                return kind;
            }
        }

        return null;
    }

    private static string Tag(int number)
    {
        var tag = new char[TagLength];
        for (var i = TagLength - 1; i >= 0; i--, number /= 26)
        {
            tag[i] = (char)('A' + number % 26);
        }

        return new string(tag);
    }
}
