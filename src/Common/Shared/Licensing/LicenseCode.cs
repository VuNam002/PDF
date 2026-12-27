using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text;

namespace PdfTricc.Shared.Licensing;

/// <summary>
/// Mã kích hoạt: mã máy, ngày cấp, ngày hết hạn và chữ ký ECDSA P-256. App chỉ giữ khoá công khai nên không tự tạo được mã;
/// khoá bí mật nằm trong công cụ tools/TaoMa, trên máy của người bán.
/// </summary>
/// <param name="Expires">null là dùng vĩnh viễn. Dùng được tới hết ngày này.</param>
public sealed record LicenseCode(ulong Machine, DateOnly Issued, DateOnly? Expires)
{
    /// <summary>Khoá công khai đi với khoá bí mật của người bán. Đổi khoá thì mọi mã đã cấp mất hiệu lực.</summary>
    public const string PublicKey = "MFkwEwYHKoZIzj0CAQYIKoZIzj0DAQcDQgAEc6P+vMjeaBJ4K7clZpeYgz+iPfSBhfk9WLS484nqv8M1rdh1obF8GJzpYdR555AN2gjXdyKbRFIA0EIaRw185g==";

    private const byte Version = 1;
    private const int BodySize = 13;
    private const int SignatureSize = 64;
    private const int MachineLetters = 12;

    // Bảng Crockford: không có I, L, O, U nên đọc và chép lại không nhầm.
    private const string Letters = "0123456789ABCDEFGHJKMNPQRSTVWXYZ";

    public string ToText(ECDsa privateKey)
    {
        var body = Body();
        return Group(Encode([.. body, .. privateKey.SignData(body, HashAlgorithmName.SHA256)]), 6);
    }

    /// <summary>null là mã sai, thiếu chữ, hoặc không do người bán cấp. Chưa xét mã máy và ngày hết hạn.</summary>
    public static LicenseCode? Read(string? text)
    {
        if (Decode(text) is not { Length: BodySize + SignatureSize } data || data[0] != Version)
        {
            return null;
        }

        var body = data.AsSpan(0, BodySize);
        using var key = ECDsa.Create();
        key.ImportSubjectPublicKeyInfo(Convert.FromBase64String(PublicKey), out _);
        if (!key.VerifyData(body, data.AsSpan(BodySize), HashAlgorithmName.SHA256))
        {
            return null;
        }

        var expires = BinaryPrimitives.ReadUInt16BigEndian(body[11..]);
        return new LicenseCode(
            BinaryPrimitives.ReadUInt64BigEndian(body[1..]),
            ToDate(BinaryPrimitives.ReadUInt16BigEndian(body[9..])),
            expires == 0 ? null : ToDate(expires));
    }

    /// <summary>Mã máy để đọc và gửi đi, ví dụ 7K2F-9QXM-41AB.</summary>
    public static string MachineText(ulong machine)
    {
        var text = new StringBuilder();
        for (var shift = (MachineLetters - 1) * 5; shift >= 0; shift -= 5)
        {
            text.Append(Letters[(int)(machine >> shift & 31)]);
        }

        return Group(text.ToString(), 4);
    }

    public static ulong? ReadMachine(string? text)
    {
        var values = Values(text);
        return values is { Count: MachineLetters } ? values.Aggregate(0UL, (all, v) => all << 5 | (uint)v) : null;
    }

    private byte[] Body()
    {
        var body = new byte[BodySize];
        body[0] = Version;
        BinaryPrimitives.WriteUInt64BigEndian(body.AsSpan(1), Machine);
        BinaryPrimitives.WriteUInt16BigEndian(body.AsSpan(9), FromDate(Issued));
        BinaryPrimitives.WriteUInt16BigEndian(body.AsSpan(11), Expires is { } day ? FromDate(day) : (ushort)0);
        return body;
    }

    // Số ngày kể từ 1/1/2020, đủ tới năm 2199.
    private static readonly DateOnly Start = new(2020, 1, 1);

    private static ushort FromDate(DateOnly day) => checked((ushort)(day.DayNumber - Start.DayNumber));

    private static DateOnly ToDate(ushort days) => Start.AddDays(days);

    private static string Group(string text, int size) => string.Join('-', text.Chunk(size).Select(c => new string(c)));

    private static string Encode(byte[] data)
    {
        var text = new StringBuilder();
        var (bits, count) = (0, 0);
        foreach (var b in data)
        {
            bits = (bits << 8 | b) & 0xFFFF;
            for (count += 8; count >= 5; count -= 5)
            {
                text.Append(Letters[bits >> (count - 5) & 31]);
            }
        }

        return count == 0 ? text.ToString() : text.Append(Letters[bits << (5 - count) & 31]).ToString();
    }

    private static byte[]? Decode(string? text)
    {
        if (Values(text) is not { } values)
        {
            return null;
        }

        var data = new List<byte>();
        var (bits, count) = (0, 0);
        foreach (var v in values)
        {
            bits = (bits << 5 | v) & 0xFFFF;
            count += 5;
            if (count >= 8)
            {
                count -= 8;
                data.Add((byte)(bits >> count));
            }
        }

        return [.. data];
    }

    // Bỏ qua gạch nối, khoảng trắng, xuống dòng do ứng dụng nhắn tin chèn vào; có ký tự lạ thì null.
    private static List<int>? Values(string? text)
    {
        var values = new List<int>();
        foreach (var c in (text ?? string.Empty).ToUpperInvariant())
        {
            if (c is '-' or '\u200B' || char.IsWhiteSpace(c))
            {
                continue;
            }

            var value = Letters.IndexOf(c switch { 'O' => '0', 'I' or 'L' => '1', _ => c });
            if (value < 0)
            {
                return null;
            }

            values.Add(value);
        }

        return values;
    }
}
