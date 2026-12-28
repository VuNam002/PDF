using System.Buffers.Binary;
using System.Globalization;
using System.IO.Compression;
using System.Text;

namespace PdfTricc.Infrastructure.Pdf;

/// <summary>
/// Viết lại file cho gọn: thay ảnh bằng bản nhỏ hơn, nén lại các luồng dữ liệu, gộp luồng giống hệt nhau, bỏ đối tượng không ai dùng,
/// và gói các đối tượng nhỏ vào object stream (PDFium tháo hết các gói này ra khi ghi). Nội dung trang không đổi.
/// </summary>
internal sealed class PdfCompressor : PdfPlainFile
{
    private const int MaxInflated = 256 << 20;
    private const int PackSize = 200;
    private const int MinImage = 8 << 10;

    private readonly string _trailer;
    private readonly SortedDictionary<int, Item> _items = [];

    private sealed class Item
    {
        public required byte[] Body { get; set; } // với luồng dữ liệu thì chỉ là từ điển
        public byte[]? Stream { get; set; }
        public Dictionary<string, string>? Entries { get; set; } // Latin1, chỉ có ở luồng dữ liệu
        public string? ImageKey { get; set; }

        public string Entry(string name) => Entries!.TryGetValue(name, out var value) ? value : string.Empty;
    }

    /// <param name="plain">File do <see cref="PdfiumWriter"/> ghi, không mã hoá.</param>
    public PdfCompressor(byte[] plain) : base(plain)
    {
        _trailer = ReadXref();
        foreach (var (number, (offset, _)) in Objects)
        {
            _items[number] = ReadItem(number, offset);
        }

        DropUnused();
        FindImages();
    }

    /// <summary>Các ảnh nén lại được: mã băm và có đang là JPEG không.</summary>
    public Dictionary<string, bool> Images { get; } = [];

    // ---- Đọc ----

    private Item ReadItem(int number, int offset)
    {
        At = offset;
        if (Integer() != number)
        {
            throw Unexpected();
        }

        Integer();
        Expect("obj");
        SkipSpace();
        var from = At;
        var depth = 0;
        while (depth > 0 || !(Follows("endobj") || Follows("stream")))
        {
            depth += Step();
        }

        var body = Data[from..At];
        if (!Follows("stream"))
        {
            return new Item { Body = body };
        }

        var start = At + "stream".Length;
        start += Data[start] == '\r' ? 1 : 0;
        start += Data[start] == '\n' ? 1 : 0;
        var entries = ReadEntries(body);
        if (!entries.TryGetValue("Length", out var text))
        {
            throw Unexpected();
        }

        At = from + FindEntry(body, "Length");
        var length = LengthValue();
        if (length > Data.Length - start)
        {
            throw Unexpected();
        }

        entries.Remove("Length");
        return new Item { Body = body, Stream = Data[start..(start + length)], Entries = entries };
    }

    /// <summary>Đi qua một phần tử; trả về thay đổi của độ sâu.</summary>
    private int Step() => Step(this);

    private static int Step(PdfScanner scanner)
    {
        switch (scanner.Current)
        {
            case (byte)'(':
                scanner.LiteralString();
                return 0;
            case (byte)'/':
                scanner.Name();
                return 0;
            case (byte)'<' when scanner.Next != '<':
                scanner.HexString();
                return 0;
            case (byte)'<':
                scanner.At += 2;
                return 1;
            case (byte)'>':
                scanner.At += 2;
                return -1;
            case (byte)'%':
                while (scanner.Current is not ((byte)'\r' or (byte)'\n'))
                {
                    scanner.At++;
                }

                return 0;
            default:
                scanner.At++;
                return 0;
        }
    }

    private static Dictionary<string, string> ReadEntries(byte[] dictionary)
    {
        var entries = new Dictionary<string, string>();
        Walk(dictionary, (name, from, to) => entries[name] = Encoding.Latin1.GetString(dictionary, from, to - from).Trim());
        return entries;
    }

    private static int FindEntry(byte[] dictionary, string wanted)
    {
        var at = 0;
        Walk(dictionary, (name, from, _) => at = name == wanted ? from : at);
        return at;
    }

    private static void Walk(byte[] dictionary, Action<string, int, int> found)
    {
        var scanner = new PdfScanner(dictionary);
        scanner.Expect("<<");
        while (scanner.SkipSpace() == '/')
        {
            var name = scanner.Name();
            scanner.SkipSpace();
            var from = scanner.At;
            scanner.SkipValue();
            found(name, from, scanner.At);
        }
    }

    /// <summary>Các tham chiếu "5 0 R" trong một đối tượng.</summary>
    private static List<(int From, int To, int Number)> References(byte[] body)
    {
        var result = new List<(int, int, int)>();
        var scanner = new PdfScanner(body);
        var (first, second) = ((From: -1, Value: 0), (From: -1, Value: 0)); // hai số nguyên đứng ngay trước
        while (scanner.At < body.Length)
        {
            var c = scanner.Current;
            if (PdfScanner.IsSpace(c))
            {
                scanner.At++;
            }
            else if (PdfScanner.IsDelimiter(c))
            {
                if (c is (byte)'[' or (byte)']')
                {
                    scanner.At++;
                }
                else
                {
                    Step(scanner);
                }

                (first, second) = ((-1, 0), (-1, 0));
            }
            else
            {
                var from = scanner.At;
                while (scanner.At < body.Length && !PdfScanner.IsSpace(body[scanner.At]) && !PdfScanner.IsDelimiter(body[scanner.At]))
                {
                    scanner.At++;
                }

                var word = body.AsSpan(from, scanner.At - from);
                if (word.SequenceEqual("R"u8) && first.From >= 0 && second.From >= 0)
                {
                    result.Add((first.From, scanner.At, first.Value));
                    (first, second) = ((-1, 0), (-1, 0));
                }
                else
                {
                    var isNumber = int.TryParse(word, NumberStyles.None, CultureInfo.InvariantCulture, out var value);
                    (first, second) = isNumber ? (second, (from, value)) : ((-1, 0), (-1, 0));
                }
            }
        }

        return result;
    }

    private void DropUnused()
    {
        var used = new HashSet<int>();
        var waiting = new Stack<int>(References(Encoding.Latin1.GetBytes(_trailer)).Select(r => r.Number));
        while (waiting.TryPop(out var number))
        {
            if (_items.TryGetValue(number, out var item) && used.Add(number))
            {
                foreach (var (_, _, next) in References(item.Entries is null ? item.Body : Dictionary(item)))
                {
                    waiting.Push(next);
                }
            }
        }

        foreach (var number in _items.Keys.Where(n => !used.Contains(n)).ToList())
        {
            _items.Remove(number);
        }
    }

    // ---- Ảnh ----

    private void FindImages()
    {
        // Lớp trong suốt của ảnh khác thì không tự nằm trên trang; ảnh có Matte phải đúng cỡ với lớp đó.
        var repeated = new HashSet<string>();
        foreach (var item in _items.Values.Where(i => i.Stream is { Length: >= MinImage } && i.Entry("Subtype") == "/Image" && CanReplace(i)))
        {
            var key = PdfImageShrinker.Key(item.Stream);
            if (!Images.TryAdd(key, item.Entry("Filter").Contains("DCTDecode")) && !_items.Values.Where(i => i.ImageKey == key).All(i => Dictionary(i).AsSpan().SequenceEqual(Dictionary(item))))
            {
                repeated.Add(key); // cùng dữ liệu mà khác cách đọc màu
            }

            item.ImageKey = key;
        }

        foreach (var key in repeated)
        {
            Images.Remove(key);
        }
    }

    private bool CanReplace(Item image)
    {
        var filter = image.Entry("Filter");
        var components = Components(image.Entry("ColorSpace"));
        var mask = image.Entry("SMask");
        return components > 0 && image.Entry("BitsPerComponent") == "8" && image.Entry("ImageMask") != "true"
            && !filter.Contains("JPX") && !filter.Contains("JBIG2") && !filter.Contains("CCITT") && !filter.Contains("Crypt")
            && !image.Entry("Mask").StartsWith('[') // trong suốt theo màu: nén JPEG làm lệch màu
            && (image.Entry("Decode").Length == 0 || IsDefaultDecode(image.Entry("Decode"), components))
            && (mask.Length == 0 || Resolve(mask) is { Entries: { } entries } && !entries.ContainsKey("Matte"));
    }

    private static bool IsDefaultDecode(string decode, int components)
    {
        var values = decode.Trim('[', ']').Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
        return values.Length == 2 * components && values.Select((v, i) => double.TryParse(v, CultureInfo.InvariantCulture, out var n) && n == i % 2).All(ok => ok);
    }

    /// <summary>1 là xám, 3 là RGB, 0 là hệ màu khác (in ấn, bảng màu…) thì không đụng tới.</summary>
    private int Components(string space)
    {
        if (Resolve(space) is { Entries: null } target)
        {
            space = Encoding.Latin1.GetString(target.Body).Trim();
        }

        if (space is "/DeviceGray" or "/DeviceRGB")
        {
            return space == "/DeviceGray" ? 1 : 3;
        }

        var inner = space.StartsWith('[') ? space[1..].TrimStart() : string.Empty;
        return inner.StartsWith("/CalGray") ? 1
            : inner.StartsWith("/CalRGB") ? 3
            : inner.StartsWith("/ICCBased") && Resolve(inner["/ICCBased".Length..].TrimEnd(']')) is { Entries: not null } profile
                ? profile.Entry("N") switch { "1" => 1, "3" => 3, _ => 0 }
            : 0;
    }

    private Item? Resolve(string value) =>
        References(Encoding.Latin1.GetBytes(value)) is [var only] && only.To - only.From == value.Trim().Length ? _items.GetValueOrDefault(only.Number) : null;

    /// <summary>Đổi các ảnh có trong <paramref name="images"/> (theo mã băm).</summary>
    public void Replace(IReadOnlyDictionary<string, SmallImage> images)
    {
        foreach (var item in _items.Values)
        {
            if (item.ImageKey is not { } key || !images.TryGetValue(key, out var image))
            {
                continue;
            }

            foreach (var name in new[] { "DecodeParms", "Decode", "Alternates" })
            {
                item.Entries!.Remove(name);
            }

            item.Entries!["Filter"] = "/DCTDecode";
            item.Entries["ColorSpace"] = image.IsGray ? "/DeviceGray" : "/DeviceRGB";
            item.Entries["Width"] = image.Width.ToString(CultureInfo.InvariantCulture);
            item.Entries["Height"] = image.Height.ToString(CultureInfo.InvariantCulture);
            item.Stream = image.Jpeg;
        }
    }

    // ---- Ghi ----

    private static byte[] Dictionary(Item item) =>
        Encoding.Latin1.GetBytes("<<" + string.Concat(item.Entries!.Select(e => $"/{e.Key} {e.Value}")) + ">>");

    /// <summary>Nén lại cho chặt hơn; không nhỏ hơn thì giữ nguyên.</summary>
    private static void Deflate(Item item)
    {
        var filter = item.Entry("Filter").Trim('[', ']', ' ');
        if (item.Stream is not { Length: > 0 } stream || filter is not ("" or "/FlateDecode") || item.Entries!.ContainsKey("F"))
        {
            return;
        }

        var content = stream;
        if (filter.Length > 0)
        {
            try
            {
                using var zlib = new ZLibStream(new MemoryStream(stream), CompressionMode.Decompress);
                using var inflated = new MemoryStream();
                var buffer = new byte[1 << 16];
                for (int read; (read = zlib.Read(buffer)) > 0;)
                {
                    inflated.Write(buffer, 0, read);
                    if (inflated.Length > MaxInflated)
                    {
                        return;
                    }
                }

                content = inflated.ToArray();
            }
            catch (InvalidDataException)
            {
                return;
            }

            if (content.Length == 0)
            {
                return;
            }
        }

        var packed = Pack(content);
        if (packed.Length < stream.Length)
        {
            item.Stream = packed;
            item.Entries!["Filter"] = "/FlateDecode"; // DecodeParms nếu có thì vẫn đúng: dữ liệu bên trong không đổi
        }
    }

    private static byte[] Pack(byte[] content)
    {
        using var packed = new MemoryStream();
        using (var zlib = new ZLibStream(packed, CompressionLevel.SmallestSize, leaveOpen: true))
        {
            zlib.Write(content);
        }

        return packed.ToArray();
    }

    public byte[] Write()
    {
        Parallel.ForEach(_items.Values.Where(i => i.Entries is not null), new ParallelOptions { MaxDegreeOfParallelism = Math.Clamp(Environment.ProcessorCount - 1, 1, 6) }, Deflate);

        // Đánh số lại; luồng giống hệt nhau (phông, ảnh chèn nhiều lần) dùng chung một số.
        var numbers = new Dictionary<int, int>();
        var kept = new List<Item>();
        var known = new Dictionary<string, int>();
        foreach (var (number, item) in _items)
        {
            var key = item.Entries is null ? null : PdfImageShrinker.Key(Dictionary(item)) + PdfImageShrinker.Key(item.Stream);
            if (key is not null && known.TryGetValue(key, out var same))
            {
                numbers[number] = same;
                continue;
            }

            kept.Add(item);
            numbers[number] = kept.Count;
            if (key is not null)
            {
                known[key] = kept.Count;
            }
        }

        using var output = new MemoryStream();
        var places = new List<(byte Kind, long Where, int Index)> { (0, 0, 65535) }; // theo số đối tượng
        output.Write([.. "%PDF-1.7\n%"u8, 0xE2, 0xE3, 0xCF, 0xD3, (byte)'\n']);
        var loose = new List<(int Number, byte[] Body)>();
        for (var i = 0; i < kept.Count; i++)
        {
            places.Add(default);
            if (kept[i] is { Entries: not null } item)
            {
                WriteStream(i + 1, Renumber(Dictionary(item), numbers), item.Stream!);
            }
            else
            {
                loose.Add((i + 1, Renumber(kept[i].Body, numbers)));
            }
        }

        foreach (var pack in loose.Chunk(PackSize))
        {
            var number = places.Count;
            places.Add(default);
            var (index, bodies) = (new StringBuilder(), new MemoryStream());
            for (var i = 0; i < pack.Length; i++)
            {
                index.Append(CultureInfo.InvariantCulture, $"{pack[i].Number} {bodies.Length} ");
                bodies.Write(pack[i].Body);
                bodies.WriteByte((byte)'\n');
                places[pack[i].Number] = (2, number, i);
            }

            var head = Encoding.ASCII.GetBytes(index.ToString());
            WriteStream(number, Encoding.ASCII.GetBytes($"<</Type/ObjStm/N {pack.Length}/First {head.Length}/Filter/FlateDecode>>"), Pack([.. head, .. bodies.ToArray()]));
        }

        var last = places.Count;
        var start = output.Length;
        places.Add((1, start, 0));
        var table = new byte[places.Count * 7];
        for (var i = 0; i < places.Count; i++)
        {
            var row = table.AsSpan(i * 7, 7);
            row[0] = places[i].Kind;
            BinaryPrimitives.WriteUInt32BigEndian(row[1..], checked((uint)places[i].Where));
            BinaryPrimitives.WriteUInt16BigEndian(row[5..], (ushort)places[i].Index);
        }

        var trailer = Encoding.Latin1.GetString(Renumber(Encoding.Latin1.GetBytes(_trailer), numbers));
        WriteStream(last, Encoding.Latin1.GetBytes($"<</Type/XRef/Size {last + 1}/W[1 4 2]/Filter/FlateDecode{trailer}>>"), Pack(table));
        output.Write(Encoding.ASCII.GetBytes($"startxref\n{start}\n%%EOF\n"));
        return output.ToArray();

        void WriteStream(int number, byte[] dictionary, byte[] content)
        {
            if (number < places.Count)
            {
                places[number] = (1, output.Length, 0);
            }

            output.Write(Encoding.ASCII.GetBytes($"{number} 0 obj\n"));
            output.Write(dictionary, 0, dictionary.Length - 2);
            output.Write(Encoding.ASCII.GetBytes($"/Length {content.Length}>>\nstream\r\n"));
            output.Write(content);
            output.Write("\r\nendstream\nendobj\n"u8);
        }
    }

    private static byte[] Renumber(byte[] body, Dictionary<int, int> numbers)
    {
        var result = new MemoryStream(body.Length);
        var at = 0;
        foreach (var (from, to, number) in References(body))
        {
            result.Write(body, at, from - at);
            result.Write(numbers.TryGetValue(number, out var other) ? Encoding.ASCII.GetBytes($"{other} 0 R") : "null"u8); // trỏ tới đối tượng không có tức là null
            at = to;
        }

        result.Write(body, at, body.Length - at);
        return result.ToArray();
    }
}
