using System.Buffers.Binary;
using System.Collections.Concurrent;
using System.Text;
using System.Text.RegularExpressions;
using PdfTricc.Application.Common.Models;

namespace PdfTricc.Infrastructure.Pdf;

/// <summary>Font đã cài trong Windows, dùng khi đổi font, thêm chữ, hoặc khi font gốc thiếu ký tự.</summary>
internal sealed class SystemFont
{
    /// <param name="Offset">Chỗ bắt đầu trong file; file .ttc chứa nhiều font.</param>
    private sealed record Face(string Path, int Offset, string Family, bool Bold, bool Italic, bool Vietnamese);

    private const int MaxBytes = 8_000_000; // nhúng nguyên font vào PDF: font chữ Hán nặng tới 20–40 MB thì bỏ qua
    private const string VietnameseLetters = "ĂăÂâĐđÊêÔôƠơƯưẠạẢảẤấỆệỘộỮữỲỳỸỹ";

    // Tên trong PDF hay có đuôi lạ, chỉ cần bắt đầu giống là nhận.
    private static readonly string[] Common = ["Times New Roman", "Arial", "Calibri", "Tahoma", "Verdana", "Segoe UI", "Courier New"];

    private static readonly Dictionary<string, SystemFont> Loaded = [];
    private static readonly ConcurrentDictionary<string, string?> Matches = new();
    private static readonly ILookup<string, Face> Faces = Installed().ToLookup(f => f.Family);

    // Tên dài thử trước để "Arial Narrow" không bị nhận thành "Arial".
    private static readonly (string Key, string Family)[] Keys = [.. Faces.Select(g => (Key(g.Key), g.Key)).Where(k => k.Item1.Length > 2).OrderByDescending(k => k.Item1.Length)];

    private readonly byte[] _cmap;

    private SystemFont(string family, byte[] data, bool slant)
    {
        Family = family;
        Data = data;
        Slant = slant;
        var (at, length) = Tables(data.AsSpan(12, 16 * U16(data, 4)))["cmap"];
        _cmap = data[at..(at + length)];
    }

    /// <summary>Font đủ dấu tiếng Việt đứng trước, rồi tới các font còn lại; mỗi nhóm theo thứ tự chữ cái.</summary>
    public static IReadOnlyList<string> Families { get; } =
        [.. Faces.OrderByDescending(g => g.Any(f => f.Vietnamese)).ThenBy(g => g.Key, StringComparer.OrdinalIgnoreCase).Select(g => g.Key)];

    /// <summary>Font chỉ có bề rộng ký tự, không có hình; dùng cho lớp chữ ẩn trên ảnh scan.</summary>
    public static SystemFont Hollow => _hollow ??= MakeHollow(Get("Arial", false, false));

    private static SystemFont? _hollow;

    private static SystemFont MakeHollow(SystemFont widths) => new(HollowFont.Name, HollowFont.Build(widths.Data, c => GlyphOf(widths._cmap, c)), slant: false);

    public string Family { get; }

    public byte[] Data { get; }

    /// <summary>Font không có kiểu nghiêng riêng: phải tự xiên chữ.</summary>
    public bool Slant { get; }

    /// <summary>PDFium lặng lẽ bỏ ký tự thiếu mà không báo lỗi, nên phải tự tra trong font.</summary>
    public bool Has(char c) => HasGlyph(_cmap, c);

    /// <summary>Tên trong PDF ("ABCDEF+TimesNewRomanPS-BoldMT") thành tên font Windows, null nếu không có font tương ứng.</summary>
    public static string? FamilyFor(string pdfName) => Matches.GetOrAdd(pdfName, static pdf =>
    {
        var name = Key(pdf);
        return Keys.FirstOrDefault(k => name.StartsWith(k.Key, StringComparison.Ordinal) && Regex.IsMatch(name[k.Key.Length..], "^(ps|mt|regular|roman|normal|bold|italic|oblique)*$")).Family
            ?? Common.FirstOrDefault(f => Faces.Contains(f) && name.StartsWith(Key(f), StringComparison.Ordinal))
            ?? (name.StartsWith("times", StringComparison.Ordinal) ? "Times New Roman"
                : name.StartsWith("helvetica", StringComparison.Ordinal) ? "Arial"
                : name.StartsWith("courier", StringComparison.Ordinal) ? "Courier New"
                : null);
    });

    /// <summary>Font Windows cùng kiểu với phông của LaTeX (CMR10, LMSans10, VNTT10, SFRM1000), null nếu không phải. Các phông này không khai có chân hay không.</summary>
    public static string? LatexFamily(string pdfName) => Regex.Match(pdfName, "^(?:(?:CM|VN|SF|EC)(?<kind>[A-Z]+)[0-9]+$|LM(?<kind>Roman|Sans|Mono))", RegexOptions.IgnoreCase) is { Success: true } match
        ? match.Groups["kind"].Value.ToUpperInvariant() switch
        {
            var kind when kind.StartsWith("TT", StringComparison.Ordinal) || kind.StartsWith("SLTT", StringComparison.Ordinal) || kind == "MONO" => "Courier New",
            var kind when kind.StartsWith("SS", StringComparison.Ordinal) || kind == "SANS" => "Arial",
            _ => "Times New Roman",
        }
        : null;

    public static SystemFont Get(string family, bool bold, bool italic)
    {
        var faces = Faces.Contains(family) ? Faces[family] : Faces.Contains("Arial") ? Faces["Arial"] : Faces.First();

        // Không có đúng kiểu thì lấy kiểu gần nhất, ưu tiên đúng độ đậm vì nghiêng tự xiên được.
        var face = faces.OrderBy(f => (f.Bold == bold ? 0 : 2) + (f.Italic == italic ? 0 : 1)).First();
        var slant = italic && !face.Italic;
        var key = $"{face.Path}|{face.Offset}|{slant}";
        if (!Loaded.TryGetValue(key, out var font))
        {
            Loaded[key] = font = new SystemFont(face.Family, Extract(File.ReadAllBytes(face.Path), face.Offset), slant);
        }

        return font;
    }

    private static string Key(string name) => string.Concat(name.Where(char.IsLetterOrDigit)).ToLowerInvariant();

    // ---- Đọc các font đã cài ----

    private static List<Face> Installed()
    {
        string[] folders =
        [
            Environment.GetFolderPath(Environment.SpecialFolder.Fonts),
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Microsoft", "Windows", "Fonts"), // cài riêng cho một người dùng
        ];
        var faces = new List<Face>();
        foreach (var path in folders.Where(Directory.Exists).SelectMany(f => Directory.EnumerateFiles(f)).Order(StringComparer.OrdinalIgnoreCase))
        {
            if (Path.GetExtension(path).ToLowerInvariant() is not (".ttf" or ".ttc"))
            {
                continue;
            }

            try
            {
                using var file = File.OpenRead(path);
                var head = Read(file, 0, 12);
                var starts = new List<int> { 0 };
                if (Encoding.ASCII.GetString(head, 0, 4) == "ttcf")
                {
                    var count = I32(head, 8);
                    var offsets = Read(file, 12, 4 * count);
                    starts = [.. Enumerable.Range(0, count).Select(i => I32(offsets, 4 * i))];
                }

                faces.AddRange(starts.Select(s => ReadFace(file, path, s)).OfType<Face>());
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or OverflowException or KeyNotFoundException)
            {
                // File font hỏng hoặc không đọc được: bỏ qua, còn nhiều font khác.
            }
        }

        return faces;
    }

    /// <summary>null là font không nhúng vào PDF được, hoặc không có chữ cái thường.</summary>
    private static Face? ReadFace(FileStream file, string path, int start)
    {
        var head = Read(file, start, 12);
        if (I32(head, 0) != 0x00010000)
        {
            return null; // PDFium chỉ nhúng được TrueType
        }

        var tables = Tables(Read(file, start + 12, 16 * U16(head, 4)));
        if (!tables.ContainsKey("glyf") || tables.Values.Sum(t => (long)t.Length) > MaxBytes)
        {
            return null;
        }

        var style = Read(file, tables["OS/2"].At, 64);
        var names = Read(file, tables["name"].At, tables["name"].Length);
        var family = FamilyName(names);
        if ((U16(style, 8) & 0xF) == 2 || family is null || PdfTextStyle.IsLegacyFont(family))
        {
            return null; // cấm nhúng, hoặc font mã cũ TCVN3/VNI: gõ Unicode vào sẽ sai chữ
        }

        var cmap = Read(file, tables["cmap"].At, tables["cmap"].Length);
        var selection = U16(style, 62);
        return "Aa1".All(c => HasGlyph(cmap, c))
            ? new Face(path, start, family, (selection & 0x20) != 0, (selection & 1) != 0, VietnameseLetters.All(c => HasGlyph(cmap, c)))
            : null;
    }

    private static string? FamilyName(byte[] names)
    {
        string? family = null;
        for (var i = 0; i < U16(names, 2); i++)
        {
            var record = 6 + i * 12;
            var english = U16(names, record + 4) == 0x409;
            if (U16(names, record) == 3 && U16(names, record + 6) == 1 && (family is null || english))
            {
                family = Encoding.BigEndianUnicode.GetString(names, U16(names, 4) + U16(names, record + 10), U16(names, record + 8));
            }
        }

        return family;
    }

    /// <summary>PDF không nhận file .ttc: lấy riêng một font ra thành file .ttf.</summary>
    private static byte[] Extract(byte[] file, int start)
    {
        if (Encoding.ASCII.GetString(file, 0, 4) != "ttcf")
        {
            return file;
        }

        var count = U16(file, start + 4);
        var directory = file[start..(start + 12 + 16 * count)];
        var tables = new List<byte[]>();
        var at = directory.Length;
        for (var i = 0; i < count; i++)
        {
            var record = 12 + 16 * i;
            var (from, length) = (I32(directory, record + 8), I32(directory, record + 12));
            var table = new byte[(length + 3) / 4 * 4];
            file.AsSpan(from, length).CopyTo(table);
            BinaryPrimitives.WriteInt32BigEndian(directory.AsSpan(record + 8), at);
            tables.Add(table);
            at += table.Length;
        }

        return [.. directory, .. tables.SelectMany(t => t)];
    }

    private static Dictionary<string, (int At, int Length)> Tables(ReadOnlySpan<byte> directory)
    {
        var tables = new Dictionary<string, (int, int)>();
        for (var at = 0; at < directory.Length; at += 16)
        {
            tables[Encoding.ASCII.GetString(directory.Slice(at, 4))] = (BinaryPrimitives.ReadInt32BigEndian(directory[(at + 8)..]), BinaryPrimitives.ReadInt32BigEndian(directory[(at + 12)..]));
        }

        return tables;
    }

    /// <summary>Tra bảng Unicode (kiểu 4) của font.</summary>
    private static bool HasGlyph(byte[] cmap, int c) => GlyphOf(cmap, c) != 0;

    private static int GlyphOf(byte[] cmap, int c)
    {
        for (var i = 0; i < U16(cmap, 2); i++)
        {
            var record = 4 + i * 8;
            var table = I32(cmap, record + 4);
            if (U16(cmap, record) != 3 || U16(cmap, record + 2) != 1 || U16(cmap, table) != 4)
            {
                continue;
            }

            var twice = U16(cmap, table + 6); // số đoạn nhân 2
            for (var s = 0; s < twice; s += 2)
            {
                if (U16(cmap, table + 14 + s) < c)
                {
                    continue;
                }

                var start = U16(cmap, table + 16 + twice + s);
                if (start > c)
                {
                    return 0;
                }

                var offsetAt = table + 16 + 3 * twice + s;
                var offset = U16(cmap, offsetAt);
                var glyphAt = offsetAt + offset + (c - start) * 2;
                var delta = U16(cmap, table + 16 + 2 * twice + s);
                var glyph = offset == 0 ? c : glyphAt + 1 < cmap.Length ? U16(cmap, glyphAt) : 0;
                return offset != 0 && glyph == 0 ? 0 : (glyph + delta) & 0xFFFF;
            }
        }

        return 0;
    }

    private static byte[] Read(FileStream file, int at, int length)
    {
        var data = new byte[length];
        file.Position = at;
        file.ReadExactly(data);
        return data;
    }

    private static int U16(byte[] data, int at) => BinaryPrimitives.ReadUInt16BigEndian(data.AsSpan(at));

    private static int I32(byte[] data, int at) => BinaryPrimitives.ReadInt32BigEndian(data.AsSpan(at));
}
