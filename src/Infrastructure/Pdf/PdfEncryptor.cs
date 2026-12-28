using System.Buffers.Binary;
using System.Globalization;
using System.Numerics;
using System.Security.Cryptography;
using System.Text;
using PdfTricc.Application.Common.Models;

namespace PdfTricc.Infrastructure.Pdf;

/// <summary>
/// Đặt mật khẩu cho file PDF (AES-256, ISO 32000-2 mục 7.6, revision 6). PDFium không mã hoá được nên làm trên bản không mã hoá
/// mà PDFium vừa ghi ra: bản đó luôn có bảng xref thường, không có object stream mới. Mọi chuỗi và luồng dữ liệu đều được mã hoá.
/// </summary>
internal sealed class PdfEncryptor : PdfPlainFile
{
    private const int BlockSize = 16;

    private readonly Aes _aes = Aes.Create();

    private PdfEncryptor(byte[] data) : base(data)
    {
        _aes.Key = RandomNumberGenerator.GetBytes(32);
    }

    /// <param name="plain">File do <see cref="PdfiumWriter"/> ghi, không mã hoá.</param>
    public static void Write(byte[] plain, PdfProtection protection, Stream output)
    {
        var encryptor = new PdfEncryptor(plain);
        using (encryptor._aes)
        {
            encryptor.Write(protection, output);
        }
    }

    private void Write(PdfProtection protection, Stream output)
    {
        var trailer = ReadXref();
        var position = 0L;
        var offsets = new SortedDictionary<int, (long Offset, int Generation)>();
        Emit([.. "%PDF-2.0\n%"u8, 0xE2, 0xE3, 0xCF, 0xD3, (byte)'\n']);
        foreach (var (number, (offset, generation)) in Objects.OrderBy(o => o.Value.Offset))
        {
            offsets[number] = (position, generation);
            Emit(Encoding.ASCII.GetBytes($"{number} {generation} obj\n"));
            Emit(ReadObject(number, offset));
            Emit("\nendobj\n"u8);
        }

        var encrypt = (Objects.Count == 0 ? 0 : Objects.Keys.Max()) + 1;
        offsets[encrypt] = (position, 0);
        Emit(Encoding.ASCII.GetBytes($"{encrypt} 0 obj\n{EncryptDictionary(protection)}\nendobj\n"));

        var start = position;
        var table = new StringBuilder("xref\n0 1\n0000000000 65535 f\r\n");
        foreach (var (number, (offset, generation)) in offsets)
        {
            table.Append(CultureInfo.InvariantCulture, $"{number} 1\n{offset:D10} {generation:D5} n\r\n");
        }

        table.Append(CultureInfo.InvariantCulture, $"trailer\n<<{trailer}/Size {encrypt + 1}/Encrypt {encrypt} 0 R>>\nstartxref\n{start}\n%%EOF\n");
        Emit(Encoding.Latin1.GetBytes(table.ToString()));

        void Emit(ReadOnlySpan<byte> bytes)
        {
            output.Write(bytes);
            position += bytes.Length;
        }
    }

    // ---- Đọc file ----

    /// <summary>Nội dung một đối tượng, chuỗi và luồng đã mã hoá.</summary>
    private byte[] ReadObject(int number, int offset)
    {
        At = offset;
        if (Integer() != number)
        {
            throw Unexpected();
        }

        Integer();
        Expect("obj");
        SkipSpace();

        var output = new MemoryStream();
        var depth = 0;
        var (lengthFrom, lengthTo, length) = (-1, -1, 0);
        var (isXref, hasOwnFilter) = (false, false);
        string? previous = null; // tên đứng ngay trước, ở tầng ngoài cùng
        while (true)
        {
            var c = Current;
            if (c == '/')
            {
                var from = At;
                var name = Name();
                output.Write(Data, from, At - from);
                isXref |= depth == 1 && previous == "Type" && name == "XRef";
                hasOwnFilter |= name == "Crypt";
                previous = depth == 1 ? name : null;
                if (previous == "Length" && IsDigit(SkipSpace()))
                {
                    output.WriteByte((byte)' ');
                    lengthFrom = (int)output.Length;
                    from = At;
                    length = LengthValue();
                    output.Write(Data, from, At - from);
                    lengthTo = (int)output.Length;
                    previous = null;
                }
            }
            else if (c == '(' || (c == '<' && Next != '<'))
            {
                var text = c == '(' ? LiteralString() : HexString();
                output.WriteByte((byte)'<');
                output.Write(Encoding.ASCII.GetBytes(Convert.ToHexString(isXref ? text : Encrypt(text))));
                output.WriteByte((byte)'>');
                previous = null;
            }
            else if (c is (byte)'<' or (byte)'>')
            {
                if (Next != c)
                {
                    throw Unexpected();
                }

                depth += c == '<' ? 1 : -1;
                output.Write(Data, At, 2);
                At += 2;
                previous = null;
            }
            else if (c == '%')
            {
                while (At < Data.Length && Current is not ((byte)'\r' or (byte)'\n'))
                {
                    At++;
                }
            }
            else if (depth == 0 && Follows("endobj"))
            {
                return output.ToArray();
            }
            else if (depth == 0 && Follows("stream"))
            {
                return WithStream();
            }
            else
            {
                if (!IsSpace(c))
                {
                    previous = null;
                }

                output.WriteByte(c);
                At++;
            }
        }

        byte[] WithStream()
        {
            At += "stream".Length;
            if (Current == '\r')
            {
                At++;
            }

            if (Current == '\n')
            {
                At++;
            }

            if (lengthFrom < 0 || length < 0 || length > Data.Length - At)
            {
                throw Unexpected();
            }

            var content = Data.AsSpan(At, length);
            var body = isXref || hasOwnFilter ? content.ToArray() : Encrypt(content);
            At += length;
            Expect("endstream");

            var dictionary = output.ToArray();
            var result = new MemoryStream(dictionary.Length + body.Length + 40);
            result.Write(dictionary, 0, lengthFrom);
            result.Write(Encoding.ASCII.GetBytes(body.Length.ToString(CultureInfo.InvariantCulture)));
            result.Write(dictionary, lengthTo, dictionary.Length - lengthTo);
            result.Write("\nstream\r\n"u8);
            result.Write(body);
            result.Write("\r\nendstream"u8);
            return result.ToArray();
        }
    }

    // ---- Mã hoá ----

    private byte[] Encrypt(ReadOnlySpan<byte> content)
    {
        var iv = RandomNumberGenerator.GetBytes(BlockSize);
        return [.. iv, .. _aes.EncryptCbc(content, iv)];
    }

    private string EncryptDictionary(PdfProtection protection)
    {
        var user = PasswordBytes(protection.OpenPassword);
        // Không đặt mật khẩu chủ sở hữu thì mật khẩu mở file có đủ quyền.
        var owner = protection.OwnerPassword.Length > 0 ? PasswordBytes(protection.OwnerPassword) : user;
        var (u, ue) = Lock(user, []);
        var (o, oe) = Lock(owner, u);
        var permissions = Permissions(protection);

        var check = new byte[BlockSize];
        BinaryPrimitives.WriteInt32LittleEndian(check, permissions);
        BinaryPrimitives.WriteInt32LittleEndian(check.AsSpan(4), -1);
        "Tadb"u8.CopyTo(check.AsSpan(8));
        RandomNumberGenerator.Fill(check.AsSpan(12));
        var perms = _aes.EncryptEcb(check, PaddingMode.None);

        return "<</Filter/Standard/V 5/R 6/Length 256/CF<</StdCF<</AuthEvent/DocOpen/CFM/AESV3/Length 32>>>>/StmF/StdCF/StrF/StdCF"
            + $"/U<{Hex(u)}>/UE<{Hex(ue)}>/O<{Hex(o)}>/OE<{Hex(oe)}>/Perms<{Hex(perms)}>/P {permissions.ToString(CultureInfo.InvariantCulture)}/EncryptMetadata true>>";

        static string Hex(byte[] bytes) => Convert.ToHexString(bytes);
    }

    private static byte[] PasswordBytes(string password)
    {
        var bytes = Encoding.UTF8.GetBytes(password.Normalize(NormalizationForm.FormKC));
        return bytes.Length <= PdfProtection.MaxPasswordBytes ? bytes : bytes[..PdfProtection.MaxPasswordBytes];
    }

    private static int Permissions(PdfProtection protection)
    {
        var bits = 0xFFFFF0C0 | 0x200; // các bit dành riêng, và luôn cho phần mềm đọc màn hình lấy chữ
        bits |= protection.AllowPrint ? 0x804u : 0;
        bits |= protection.AllowCopy ? 0x10u : 0;
        bits |= protection.AllowEdit ? 0x528u : 0; // sửa, ghi chú, điền biểu mẫu, xếp trang
        return unchecked((int)bits);
    }

    /// <summary>Hai mục của một mật khẩu: để kiểm tra mật khẩu, và khoá của file bọc bằng mật khẩu đó.</summary>
    private (byte[] Check, byte[] Key) Lock(byte[] password, byte[] user)
    {
        var (validation, salt) = (RandomNumberGenerator.GetBytes(8), RandomNumberGenerator.GetBytes(8));
        using var aes = Aes.Create();
        aes.Key = Hash(password, salt, user);
        return ([.. Hash(password, validation, user), .. validation, .. salt], aes.EncryptCbc(_aes.Key, new byte[BlockSize], PaddingMode.None));
    }

    /// <summary>Thuật toán 2.B của ISO 32000-2.</summary>
    private static byte[] Hash(byte[] password, byte[] salt, byte[] user)
    {
        var key = SHA256.HashData([.. password, .. salt, .. user]);
        using var aes = Aes.Create();
        for (var round = 0; ; round++)
        {
            byte[] once = [.. password, .. key, .. user];
            var input = new byte[once.Length * 64];
            for (var i = 0; i < 64; i++)
            {
                once.CopyTo(input, i * once.Length);
            }

            aes.Key = key[..16];
            var mixed = aes.EncryptCbc(input, key.AsSpan(16, 16), PaddingMode.None);
            key = (int)(new BigInteger(mixed.AsSpan(0, 16), isUnsigned: true, isBigEndian: true) % 3) switch
            {
                0 => SHA256.HashData(mixed),
                1 => SHA384.HashData(mixed),
                _ => SHA512.HashData(mixed),
            };
            if (round >= 63 && mixed[^1] <= round + 1 - 32)
            {
                return key[..32];
            }
        }
    }
}
