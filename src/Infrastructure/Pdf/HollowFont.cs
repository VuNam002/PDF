using System.Buffers.Binary;
using System.Text;

namespace PdfTricc.Infrastructure.Pdf;

/// <summary>
/// Dựng font cho lớp chữ ẩn: mỗi ký tự chỉ là một khung chữ nhật đúng bề rộng, nên file nặng thêm vài KB thay vì gần 1 MB.
/// Khung không bao giờ được vẽ ra, nhưng phải có: PDFium bỏ qua chữ có khung rỗng trên trang xoay.
/// Mỗi ký tự có mã riêng; font thường hay dùng chung một hình cho dấu gạch nối và dấu nối mềm, làm phần mềm khác đọc ra sai ký tự.
/// </summary>
internal static class HollowFont
{
    /// <summary>Tên riêng, để không bị nhầm với font Windows khi người dùng gõ chữ thường vào file.</summary>
    public const string Name = "NPdfOcr";

    private static readonly (int First, int Last)[] Ranges =
    [
        (0x20, 0x7E), (0xA1, 0xAC), (0xAE, 0x17F), (0x1A0, 0x1A1), (0x1AF, 0x1B0), (0x1EA0, 0x1EF9),
        (0x2013, 0x2014), (0x2018, 0x201E), (0x2020, 0x2022), (0x2026, 0x2026), (0x2030, 0x2030), (0x2039, 0x203A), (0x20AB, 0x20AC), (0x2122, 0x2122),
    ];

    /// <param name="source">Font lấy bề rộng ký tự, để vùng chọn khớp với chữ trong ảnh.</param>
    /// <param name="glyphOf">Hình của một ký tự trong <paramref name="source"/>, 0 là không có.</param>
    public static byte[] Build(byte[] source, Func<int, int> glyphOf)
    {
        var tables = Tables(source);
        var metrics = tables["hmtx"];
        var known = U16(tables["hhea"], 34); // từ hình này trở đi dùng chung bề rộng cuối
        var runs = Ranges.Select(r => Enumerable.Range(r.First, r.Last - r.First + 1).Where(c => glyphOf(c) != 0).ToList()).SelectMany(Split).ToList();
        var letters = runs.SelectMany(r => r).ToList();
        var count = letters.Count + 1; // hình 0 là ký tự thiếu

        var widths = new byte[4 * count];
        var (shapes, places) = (new List<byte>(), new byte[2 * (count + 1)]);
        var height = U16(tables["head"], 18) * 7 / 10; // chừng chiều cao chữ hoa
        for (var i = 0; i < letters.Count; i++)
        {
            var width = U16(metrics, 4 * Math.Min(glyphOf(letters[i]), known - 1));
            Put(widths, 4 * (i + 1), width);
            Put(places, 2 * (i + 1), shapes.Count / 2);
            if (letters[i] != ' ')
            {
                shapes.AddRange(Box(width, height));
            }
        }

        Put(places, 2 * count, shapes.Count / 2);
        var head = tables["head"];
        Put(head, 50, 0); // loca kiểu ngắn
        var hhea = tables["hhea"];
        Put(hhea, 34, count);
        var maxp = tables["maxp"];
        Put(maxp, 4, count);
        return Assemble(new(StringComparer.Ordinal)
        {
            ["OS/2"] = tables["OS/2"],
            ["cmap"] = CharacterMap(runs),
            ["glyf"] = [.. shapes],
            ["head"] = head,
            ["hhea"] = hhea,
            ["hmtx"] = widths,
            ["loca"] = places,
            ["maxp"] = maxp,
            ["name"] = Names(),
            ["post"] = [0, 3, 0, 0, .. new byte[28]],
        });
    }

    private static byte[] Box(int width, int height)
    {
        // Số nét, khung (4), điểm cuối, độ dài lệnh, cờ của 4 điểm, rồi khoảng dời ngang và dọc của từng điểm.
        int[] fields = [1, 0, 0, width, height, 3, 0, 0x0101, 0x0101, 0, 0, width, 0, 0, height, 0, -height];
        var shape = new byte[2 * fields.Length];
        for (var i = 0; i < fields.Length; i++)
        {
            Put(shape, 2 * i, fields[i]);
        }

        return shape;
    }

    /// <summary>Tách thành từng đoạn ký tự liền nhau.</summary>
    private static IEnumerable<List<int>> Split(List<int> letters)
    {
        var run = new List<int>();
        foreach (var c in letters)
        {
            if (run.Count > 0 && run[^1] != c - 1)
            {
                yield return run;
                run = [];
            }

            run.Add(c);
        }

        if (run.Count > 0)
        {
            yield return run;
        }
    }

    /// <summary>Bảng Unicode kiểu 4; hình đánh số từ 1 theo thứ tự ký tự.</summary>
    private static byte[] CharacterMap(List<List<int>> runs)
    {
        var segments = new List<(int First, int Last, int Glyph)>();
        var glyph = 1;
        foreach (var run in runs)
        {
            segments.Add((run[0], run[^1], glyph));
            glyph += run.Count;
        }

        segments.Add((0xFFFF, 0xFFFF, 0));
        var n = segments.Count;
        var table = new byte[12 + 16 + 8 * n];
        Put(table, 2, 1);
        Put(table, 4, 3);
        Put(table, 6, 1);
        Put(table, 10, 12);
        var power = (int)Math.Log2(n);
        int[] header = [4, 16 + 8 * n, 0, 2 * n, 2 << power, power, 2 * n - (2 << power)];
        for (var i = 0; i < header.Length; i++)
        {
            Put(table, 12 + 2 * i, header[i]);
        }

        for (var i = 0; i < n; i++)
        {
            var (first, last, start) = segments[i];
            Put(table, 26 + 2 * i, last);
            Put(table, 28 + 2 * n + 2 * i, first);
            Put(table, 28 + 4 * n + 2 * i, start - first);
        }

        return table;
    }

    private static byte[] Names()
    {
        var text = Encoding.BigEndianUnicode.GetBytes(Name);
        int[] kinds = [1, 4, 6];
        var start = 6 + 12 * kinds.Length;
        var table = new byte[start + text.Length];
        Put(table, 2, kinds.Length);
        Put(table, 4, start);
        for (var i = 0; i < kinds.Length; i++)
        {
            int[] record = [3, 1, 0x409, kinds[i], text.Length, 0];
            for (var f = 0; f < record.Length; f++)
            {
                Put(table, 6 + 12 * i + 2 * f, record[f]);
            }
        }

        text.CopyTo(table, start);
        return table;
    }

    private static Dictionary<string, byte[]> Tables(byte[] font)
    {
        var tables = new Dictionary<string, byte[]>();
        for (var i = 0; i < U16(font, 4); i++)
        {
            var record = font.AsSpan(12 + 16 * i, 16);
            var (at, length) = (BinaryPrimitives.ReadInt32BigEndian(record[8..]), BinaryPrimitives.ReadInt32BigEndian(record[12..]));
            tables[Encoding.ASCII.GetString(record[..4])] = font[at..(at + length)];
        }

        return tables;
    }

    private static byte[] Assemble(SortedDictionary<string, byte[]> tables)
    {
        var start = 12 + 16 * tables.Count;
        var result = new byte[start + tables.Values.Sum(t => (t.Length + 3) / 4 * 4)];
        var power = (int)Math.Log2(tables.Count);
        BinaryPrimitives.WriteInt32BigEndian(result, 0x00010000);
        Put(result, 4, tables.Count);
        Put(result, 6, 16 << power);
        Put(result, 8, power);
        Put(result, 10, 16 * tables.Count - (16 << power));
        var directory = 12;
        foreach (var (tag, table) in tables)
        {
            var padded = result.AsSpan(start, (table.Length + 3) / 4 * 4);
            table.CopyTo(padded);
            uint sum = 0;
            for (var i = 0; i < padded.Length; i += 4)
            {
                sum += BinaryPrimitives.ReadUInt32BigEndian(padded[i..]);
            }

            Encoding.ASCII.GetBytes(tag, result.AsSpan(directory));
            BinaryPrimitives.WriteUInt32BigEndian(result.AsSpan(directory + 4), sum);
            BinaryPrimitives.WriteInt32BigEndian(result.AsSpan(directory + 8), start);
            BinaryPrimitives.WriteInt32BigEndian(result.AsSpan(directory + 12), table.Length);
            directory += 16;
            start += padded.Length;
        }

        return result;
    }

    private static int U16(byte[] data, int at) => BinaryPrimitives.ReadUInt16BigEndian(data.AsSpan(at));

    private static void Put(byte[] data, int at, int value) => BinaryPrimitives.WriteUInt16BigEndian(data.AsSpan(at), unchecked((ushort)value));
}
