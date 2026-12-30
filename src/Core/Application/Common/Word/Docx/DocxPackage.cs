using System.IO.Compression;
using System.Text;
using System.Xml;
using System.Xml.Linq;
using static PdfTricc.Application.Common.Word.Docx.DocxNames;

namespace PdfTricc.Application.Common.Word.Docx;

/// <summary>Các phần bên trong file .docx (là một file nén). Phần nào không đụng tới thì ghi lại đúng từng byte.</summary>
internal sealed class DocxPackage
{
    private const long MaxSize = 1L << 30; // file nén độc hại có thể bung ra đầy bộ nhớ

    private readonly List<string> _order = [];
    private readonly Dictionary<string, byte[]> _parts = new(StringComparer.OrdinalIgnoreCase);

    private DocxPackage()
    {
    }

    public static DocxPackage Read(byte[] file)
    {
        var package = new DocxPackage();
        using var zip = new ZipArchive(new MemoryStream(file), ZipArchiveMode.Read);
        long total = 0;
        foreach (var entry in zip.Entries.Where(e => !e.FullName.EndsWith('/')))
        {
            total += entry.Length;
            if (total > MaxSize)
            {
                throw new InvalidDataException("File quá lớn.");
            }

            using var stream = entry.Open();
            using var buffer = new MemoryStream();
            stream.CopyTo(buffer);
            package[entry.FullName.Replace('\\', '/')] = buffer.ToArray();
        }

        return package;
    }

    public DocxPackage Copy()
    {
        var copy = new DocxPackage();
        foreach (var name in _order)
        {
            copy[name] = _parts[name];
        }

        return copy;
    }

    public IReadOnlyList<string> Names => _order;

    public byte[] this[string name]
    {
        get => _parts[name];
        set
        {
            if (!_parts.ContainsKey(name))
            {
                _order.Add(name);
            }

            _parts[name] = value;
        }
    }

    public bool Has(string name) => _parts.ContainsKey(name);

    public XDocument? Xml(string? name)
    {
        if (name is null || !_parts.TryGetValue(name, out var data))
        {
            return null;
        }

        using var reader = XmlReader.Create(new MemoryStream(data), new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null });
        return XDocument.Load(reader, LoadOptions.PreserveWhitespace);
    }

    public void Write(string name, XDocument xml)
    {
        using var buffer = new MemoryStream();
        using (var writer = XmlWriter.Create(buffer, new XmlWriterSettings { Encoding = new UTF8Encoding(false), Indent = false, CheckCharacters = false }))
        {
            new XDocument(new XDeclaration("1.0", "UTF-8", "yes"), xml.Root).Save(writer);
        }

        this[name] = buffer.ToArray();
    }

    public byte[] ToFile()
    {
        using var output = new MemoryStream();
        using (var zip = new ZipArchive(output, ZipArchiveMode.Create, leaveOpen: true))
        {
            foreach (var name in _order)
            {
                using var stream = zip.CreateEntry(name, CompressionLevel.Optimal).Open();
                stream.Write(_parts[name]);
            }
        }

        return output.ToArray();
    }

    // ---- Liên kết giữa các phần ----

    public static string RelationsOf(string part)
    {
        var at = part.LastIndexOf('/') + 1;
        return $"{part[..at]}_rels/{part[at..]}.rels";
    }

    /// <summary>Mã liên kết tới tên phần; liên kết ra ngoài file thì bỏ qua.</summary>
    public Dictionary<string, string> Links(string part)
    {
        var links = new Dictionary<string, string>();
        foreach (var link in Xml(RelationsOf(part))?.Root!.Elements(Rels + "Relationship") ?? [])
        {
            if ((string?)link.Attribute("Id") is { } id && (string?)link.Attribute("Target") is { } target && (string?)link.Attribute("TargetMode") != "External")
            {
                links[id] = Resolve(part, target);
            }
        }

        return links;
    }

    /// <summary>Mã liên kết tới địa chỉ ngoài file, như trang web.</summary>
    public Dictionary<string, string> ExternalLinks(string part)
    {
        var links = new Dictionary<string, string>();
        foreach (var link in Xml(RelationsOf(part))?.Root!.Elements(Rels + "Relationship") ?? [])
        {
            if ((string?)link.Attribute("Id") is { } id && (string?)link.Attribute("Target") is { } target && (string?)link.Attribute("TargetMode") == "External")
            {
                links[id] = target;
            }
        }

        return links;
    }

    /// <summary>Phần đầu tiên được liên kết theo loại này, ví dụ "styles".</summary>
    public string? Linked(string part, string kind) =>
        Xml(RelationsOf(part))?.Root!.Elements(Rels + "Relationship").FirstOrDefault(r => ((string?)r.Attribute("Type"))?.EndsWith("/" + kind, StringComparison.Ordinal) == true)?.Attribute("Target") is { } target
            ? Resolve(part, target.Value)
            : null;

    public string Link(string part, string kind, string target, bool isExternal = false)
    {
        var name = RelationsOf(part);
        var xml = Xml(name) ?? new XDocument(new XElement(Rels + "Relationships"));
        var used = xml.Root!.Elements().Select(e => (string?)e.Attribute("Id")).ToHashSet();
        var number = used.Count + 1;
        while (used.Contains($"rId{number}"))
        {
            number++;
        }

        xml.Root.Add(new XElement(Rels + "Relationship", new XAttribute("Id", $"rId{number}"), new XAttribute("Type", $"{R.NamespaceName}/{kind}"), new XAttribute("Target", target), isExternal ? new XAttribute("TargetMode", "External") : null));
        Write(name, xml);
        return $"rId{number}";
    }

    private static string Resolve(string part, string target)
    {
        if (target.StartsWith('/'))
        {
            return target[1..];
        }

        var path = part.Split('/')[..^1].ToList();
        foreach (var step in target.Split('/'))
        {
            if (step == "..")
            {
                if (path.Count > 0)
                {
                    path.RemoveAt(path.Count - 1);
                }
            }
            else if (step != ".")
            {
                path.Add(step);
            }
        }

        return string.Join('/', path);
    }

    /// <summary>Khai báo loại của phần mới thêm.</summary>
    public void Declare(string part, string contentType, bool byExtension)
    {
        const string name = "[Content_Types].xml";
        var xml = Xml(name)!;
        if (byExtension)
        {
            var extension = part[(part.LastIndexOf('.') + 1)..];
            if (!xml.Root!.Elements(Types + "Default").Any(d => string.Equals((string?)d.Attribute("Extension"), extension, StringComparison.OrdinalIgnoreCase)))
            {
                xml.Root.AddFirst(new XElement(Types + "Default", new XAttribute("Extension", extension), new XAttribute("ContentType", contentType)));
            }
        }
        else
        {
            xml.Root!.Add(new XElement(Types + "Override", new XAttribute("PartName", "/" + part), new XAttribute("ContentType", contentType)));
        }

        Write(name, xml);
    }
}
