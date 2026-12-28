using System.Security.Cryptography;
using System.Text;

namespace PdfTricc.Infrastructure.Pdf;

/// <summary>Đọc từng phần tử cú pháp PDF từ <see cref="At"/>. Gặp thứ không đúng cú pháp thì ném IOException.</summary>
internal class PdfScanner(byte[] data)
{
    public byte[] Data { get; } = data;

    public int At { get; set; }

    public byte Current => At < Data.Length ? Data[At] : throw Unexpected();

    public byte Next => At + 1 < Data.Length ? Data[At + 1] : throw Unexpected();

    public static bool IsSpace(byte c) => c is 0 or 9 or 10 or 12 or 13 or 32;

    public static bool IsDigit(byte c) => c is >= (byte)'0' and <= (byte)'9';

    public static bool IsDelimiter(byte c) => c is (byte)'(' or (byte)')' or (byte)'<' or (byte)'>' or (byte)'[' or (byte)']' or (byte)'{' or (byte)'}' or (byte)'/' or (byte)'%';

    public byte SkipSpace()
    {
        while (IsSpace(Current))
        {
            At++;
        }

        return Current;
    }

    public bool Follows(string word)
    {
        if (At + word.Length > Data.Length)
        {
            return false;
        }

        for (var i = 0; i < word.Length; i++)
        {
            if (Data[At + i] != word[i])
            {
                return false;
            }
        }

        return true;
    }

    public void Expect(string word)
    {
        SkipSpace();
        if (!Follows(word))
        {
            throw Unexpected();
        }

        At += word.Length;
    }

    public int Integer()
    {
        SkipSpace();
        var value = 0L;
        var from = At;
        for (; At < Data.Length && IsDigit(Data[At]) && value <= int.MaxValue; At++)
        {
            value = value * 10 + Data[At] - '0';
        }

        return At > from && value <= int.MaxValue ? (int)value : throw Unexpected();
    }

    public string Name()
    {
        var from = ++At;
        while (At < Data.Length && !IsSpace(Data[At]) && !IsDelimiter(Data[At]))
        {
            At++;
        }

        return Encoding.Latin1.GetString(Data, from, At - from);
    }

    /// <summary>Bỏ qua một giá trị trong trailer, dừng ở tên kế tiếp hoặc cuối từ điển.</summary>
    public void SkipValue()
    {
        if (Current == '/')
        {
            Name();
            return;
        }

        var depth = 0;
        while (depth > 0 || Current is not ((byte)'/' or (byte)'>'))
        {
            var c = Current;
            if (c == '(')
            {
                LiteralString();
            }
            else if (c == '<' && Next != '<')
            {
                HexString();
            }
            else if (c is (byte)'<' or (byte)'>')
            {
                depth += c == '<' ? 1 : -1;
                At += 2;
            }
            else
            {
                depth += c == '[' ? 1 : c == ']' ? -1 : 0;
                At++;
            }
        }
    }

    public byte[] LiteralString()
    {
        var text = new MemoryStream();
        var depth = 0;
        while (true)
        {
            var c = Current;
            At++;
            switch (c)
            {
                case (byte)'(':
                    if (depth++ > 0)
                    {
                        text.WriteByte(c);
                    }

                    break;
                case (byte)')':
                    if (--depth == 0)
                    {
                        return text.ToArray();
                    }

                    text.WriteByte(c);
                    break;
                case (byte)'\r': // xuống dòng kiểu nào cũng tính là \n
                    if (Current == '\n')
                    {
                        At++;
                    }

                    text.WriteByte((byte)'\n');
                    break;
                case (byte)'\\':
                    Escape(text);
                    break;
                default:
                    text.WriteByte(c);
                    break;
            }
        }
    }

    public void Escape(MemoryStream text)
    {
        var c = Current;
        At++;
        switch (c)
        {
            case (byte)'n':
                text.WriteByte((byte)'\n');
                break;
            case (byte)'r':
                text.WriteByte((byte)'\r');
                break;
            case (byte)'t':
                text.WriteByte((byte)'\t');
                break;
            case (byte)'b':
                text.WriteByte((byte)'\b');
                break;
            case (byte)'f':
                text.WriteByte((byte)'\f');
                break;
            case (byte)'\r': // gạch chéo cuối dòng: chuỗi viết tiếp ở dòng sau
                if (Current == '\n')
                {
                    At++;
                }

                break;
            case (byte)'\n':
                break;
            case >= (byte)'0' and <= (byte)'7':
                var value = c - '0';
                for (var i = 0; i < 2 && Current is >= (byte)'0' and <= (byte)'7'; i++, At++)
                {
                    value = value * 8 + Current - '0';
                }

                text.WriteByte((byte)value);
                break;
            default:
                text.WriteByte(c);
                break;
        }
    }

    public byte[] HexString()
    {
        var digits = new StringBuilder();
        for (At++; Current != '>'; At++)
        {
            if (!IsSpace(Current))
            {
                digits.Append((char)Current);
            }
        }

        At++;
        if (digits.Length % 2 != 0)
        {
            digits.Append('0');
        }

        try
        {
            return Convert.FromHexString(digits.ToString());
        }
        catch (FormatException)
        {
            throw Unexpected();
        }
    }

    // PdfiumWriter.Save báo IOException thành "không lưu được" và giữ nguyên file đích.
    public static IOException Unexpected() => new("Không đọc được bản PDFium vừa ghi.");
}

/// <summary>File do <see cref="PdfiumWriter"/> ghi, không mã hoá: luôn có bảng xref thường.</summary>
internal class PdfPlainFile(byte[] data) : PdfScanner(data)
{
    protected Dictionary<int, (int Offset, int Generation)> Objects { get; } = [];

    /// <summary>Đọc bảng xref; trả về các mục của trailer cần giữ.</summary>
    protected string ReadXref()
    {
        var last = Data.AsSpan().LastIndexOf("startxref"u8);
        if (last < 0)
        {
            throw Unexpected();
        }

        At = last + "startxref".Length;
        At = Integer();
        Expect("xref");
        while (IsDigit(SkipSpace()))
        {
            var (first, count) = (Integer(), Integer());
            for (var i = 0; i < count; i++)
            {
                var (offset, generation) = (Integer(), Integer());
                if (SkipSpace() == 'n')
                {
                    Objects[first + i] = (offset, generation);
                }

                At++;
            }
        }

        Expect("trailer");
        Expect("<<");
        var kept = new StringBuilder();
        var hasId = false;
        while (SkipSpace() == '/')
        {
            var name = Name();
            SkipSpace();
            var from = At;
            SkipValue();
            if (name is "Root" or "Info" or "ID")
            {
                hasId |= name == "ID";
                kept.Append('/').Append(name).Append(' ').Append(Encoding.Latin1.GetString(Data, from, At - from));
            }
        }

        if (!hasId) // file mã hoá bắt buộc phải có
        {
            var id = Convert.ToHexString(RandomNumberGenerator.GetBytes(16));
            kept.Append($"/ID[<{id}><{id}>]");
        }

        return kept.ToString();
    }

    /// <summary>Số, hoặc tham chiếu "5 0 R" tới một số.</summary>
    protected int LengthValue()
    {
        var value = Integer();
        var after = At;
        if (IsDigit(SkipSpace()))
        {
            Integer();
            if (SkipSpace() == 'R')
            {
                At++;
                var end = At;
                if (!Objects.TryGetValue(value, out var target))
                {
                    throw Unexpected();
                }

                At = target.Offset;
                Integer();
                Integer();
                Expect("obj");
                value = Integer();
                At = end;
                return value;
            }
        }

        At = after;
        return value;
    }
}
