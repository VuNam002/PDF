using System.Text;
using System.Xml.Linq;
using static PdfTricc.Application.Common.Word.Docx.DocxNames;

namespace PdfTricc.Application.Common.Word.Docx;

/// <summary>Định dạng chữ; null là không nói gì, để kiểu quyết định.</summary>
internal sealed record DocxRunFormat
{
    /// <summary>Tên màu tô sáng của Word và mã màu tương ứng.</summary>
    private static readonly Dictionary<string, string> Highlights = new()
    {
        ["yellow"] = "FFFF00", ["green"] = "00FF00", ["cyan"] = "00FFFF", ["magenta"] = "FF00FF", ["blue"] = "0000FF", ["red"] = "FF0000", ["darkBlue"] = "000080", ["darkCyan"] = "008080",
        ["darkGreen"] = "008000", ["darkMagenta"] = "800080", ["darkRed"] = "800000", ["darkYellow"] = "808000", ["darkGray"] = "808080", ["lightGray"] = "C0C0C0", ["black"] = "000000", ["white"] = "FFFFFF",
    };

    public bool? Bold { get; init; }

    public bool? Italic { get; init; }

    public bool? Underline { get; init; }

    /// <summary>Nét gạch chân theo cách gọi của CSS: "double", "dotted", "dashed", "wavy"; rỗng là nét đơn.</summary>
    public string? UnderlineKind { get; init; }

    public bool? Strike { get; init; }

    public string? Font { get; init; }

    public double? Size { get; init; }

    public string? Color { get; init; }

    public string? Highlight { get; init; }

    /// <summary>"super", "sub" hoặc rỗng.</summary>
    public string? Raise { get; init; }

    public string? Shade { get; init; }

    public bool? Caps { get; init; }

    public bool? SmallCaps { get; init; }

    /// <summary>Giãn thêm giữa các chữ, tính bằng điểm.</summary>
    public double? Spacing { get; init; }

    public static DocxRunFormat Read(XElement? rPr, Func<string, string?> themeFont)
    {
        if (rPr is null)
        {
            return new DocxRunFormat();
        }

        var fonts = rPr.Element(W + "rFonts");
        var theme = fonts.Val("asciiTheme") ?? fonts.Val("hAnsiTheme");
        return new DocxRunFormat
        {
            Bold = rPr.Flag("b"),
            Italic = rPr.Flag("i"),
            Underline = rPr.Element(W + "u") is { } u ? u.Val() is not (null or "none") : null,
            UnderlineKind = rPr.Element(W + "u").Val() switch
            {
                null => null,
                "double" or "wavyDouble" => "double",
                "dotted" or "dottedHeavy" => "dotted",
                "wave" or "wavyHeavy" => "wavy",
                { } kind when kind.StartsWith("da", StringComparison.Ordinal) || kind.StartsWith("dotD", StringComparison.Ordinal) => "dashed",
                _ => string.Empty,
            },
            Strike = rPr.Flag("strike") ?? rPr.Flag("dstrike"),
            Font = (theme is null ? null : themeFont(theme)) ?? fonts.Val("ascii") ?? fonts.Val("hAnsi"),
            Size = Number(rPr.Element(W + "sz").Val()) / 2,
            Color = Hex(rPr.Element(W + "color").Val()),
            Highlight = rPr.Element(W + "highlight").Val() is { } name ? Highlights.GetValueOrDefault(name, string.Empty) : null,
            Raise = rPr.Element(W + "vertAlign").Val() switch { "superscript" => "super", "subscript" => "sub", null => null, _ => string.Empty },
            Shade = Hex(rPr.Element(W + "shd").Val("fill")),
            Caps = rPr.Flag("caps"),
            SmallCaps = rPr.Flag("smallCaps"),
            Spacing = Twips(rPr.Element(W + "spacing").Val()),
        };
    }

    /// <summary>"auto" là để Word tự chọn màu, coi như không nói gì.</summary>
    public static string? Hex(string? value) => value is { Length: 6 } && value.All(char.IsAsciiHexDigit) ? value.ToUpperInvariant() : null;

    public DocxRunFormat Over(DocxRunFormat below) => new()
    {
        Bold = Bold ?? below.Bold,
        Italic = Italic ?? below.Italic,
        Underline = Underline ?? below.Underline,
        UnderlineKind = UnderlineKind ?? below.UnderlineKind,
        Strike = Strike ?? below.Strike,
        Font = Font ?? below.Font,
        Size = Size ?? below.Size,
        Color = Color ?? below.Color,
        Highlight = Highlight ?? below.Highlight,
        Raise = Raise ?? below.Raise,
        Shade = Shade ?? below.Shade,
        Caps = Caps ?? below.Caps,
        SmallCaps = SmallCaps ?? below.SmallCaps,
        Spacing = Spacing ?? below.Spacing,
    };

    /// <param name="line">Có ghi gạch chân, gạch ngang không: đặt ở cả đoạn thì chữ bên trong không bỏ được.</param>
    public string ToCss(bool line = true)
    {
        var css = new StringBuilder();
        Add("font-weight", Bold is { } b ? b ? "bold" : "normal" : null);
        Add("font-style", Italic is { } i ? i ? "italic" : "normal" : null);
        Add("text-decoration-line", line ? LineCss : null);
        Add("text-decoration-style", UnderlineKind is { Length: > 0 } kind ? kind : null);
        Add("font-family", Font is { } font ? $"'{Safe(font)}'" : null);
        Add("font-size", Size is { } size ? DocxNames.Text(size) + "pt" : null);
        Add("color", Color is { } color ? "#" + color : null);
        Add("background-color", Highlight is { Length: > 0 } h ? "#" + h : null);
        Add("background-image", Shade is { } shade ? $"linear-gradient(#{shade},#{shade})" : null);
        Add("vertical-align", Raise is { Length: > 0 } raise ? raise : null);
        Add("text-transform", Caps is { } caps ? caps ? "uppercase" : "none" : null);
        Add("font-variant-caps", SmallCaps is { } small ? small ? "small-caps" : "normal" : null);
        Add("letter-spacing", Spacing is { } space ? DocxNames.Text(space) + "pt" : null);
        return css.ToString();

        void Add(string name, string? value)
        {
            if (value is not null)
            {
                css.Append(name).Append(':').Append(value).Append(';');
            }
        }
    }

    public string? LineCss => (Underline, Strike) switch
    {
        (null, null) => null,
        (true, true) => "underline line-through",
        (true, _) => "underline",
        (_, true) => "line-through",
        _ => "none",
    };

    // Tên phông lấy từ file nên không được để nó chen thêm CSS.
    private static string Safe(string font) => new(font.Where(c => char.IsLetterOrDigit(c) || c is ' ' or '-' or '_' or '.' or '&' or '(' or ')').ToArray());

    /// <summary>Ghi những chỗ đã đổi so với <paramref name="old"/> (định dạng gốc của <paramref name="rPr"/>), phần còn lại giữ nguyên.</summary>
    public void Write(XElement rPr, DocxRunFormat old)
    {
        if (Bold != old.Bold)
        {
            Flag("b", Bold);
            Flag("bCs", Bold);
        }

        if (Italic != old.Italic)
        {
            Flag("i", Italic);
            Flag("iCs", Italic);
        }

        if ((Underline ?? false) != (old.Underline ?? false) || (Underline == true && (UnderlineKind ?? string.Empty) != (old.UnderlineKind ?? string.Empty)) || (Underline == false && rPr.Element(W + "u") is null && rPr.Element(W + "rStyle") is not null))
        {
            rPr.SetRun("u", new XAttribute(W + "val", Underline != true ? "none" : UnderlineKind switch { "double" => "double", "dotted" => "dotted", "dashed" => "dash", "wavy" => "wave", _ => "single" }));
        }

        if ((Strike ?? false) != (old.Strike ?? false))
        {
            rPr.Drop("dstrike");
            Flag("strike", Strike);
        }

        if (!string.Equals(Font ?? string.Empty, old.Font is null ? string.Empty : Safe(old.Font), StringComparison.OrdinalIgnoreCase))
        {
            rPr.Drop("rFonts");
            if (Font is { Length: > 0 })
            {
                rPr.SetRun("rFonts", new XAttribute(W + "ascii", Font), new XAttribute(W + "hAnsi", Font), new XAttribute(W + "eastAsia", Font), new XAttribute(W + "cs", Font));
            }
        }

        if (Size != old.Size)
        {
            rPr.Drop("sz", "szCs");
            if (Size is { } size)
            {
                rPr.SetRun("sz", new XAttribute(W + "val", (int)Math.Round(size * 2)));
                rPr.SetRun("szCs", new XAttribute(W + "val", (int)Math.Round(size * 2)));
            }
        }

        if ((Color ?? string.Empty) != (old.Color ?? string.Empty))
        {
            rPr.Drop("color");
            if (Color is { Length: 6 })
            {
                rPr.SetRun("color", new XAttribute(W + "val", Color));
            }
        }

        if ((Highlight ?? string.Empty) != (old.Highlight ?? string.Empty))
        {
            rPr.Drop("highlight", "shd");
            if (Highlight is { Length: 6 } && Highlights.FirstOrDefault(h => h.Value == Highlight).Key is { } name)
            {
                rPr.SetRun("highlight", new XAttribute(W + "val", name));
            }
            else if (Highlight is { Length: 6 }) // Word chỉ có 16 màu tô sáng, màu khác thì dùng nền chữ
            {
                rPr.SetRun("shd", new XAttribute(W + "val", "clear"), new XAttribute(W + "color", "auto"), new XAttribute(W + "fill", Highlight));
            }
        }

        if ((Raise ?? string.Empty) != (old.Raise ?? string.Empty))
        {
            rPr.Drop("vertAlign");
            if (Raise is "super" or "sub")
            {
                rPr.SetRun("vertAlign", new XAttribute(W + "val", Raise + "script"));
            }
        }

        if (Caps != old.Caps)
        {
            Flag("caps", Caps);
        }

        if (SmallCaps != old.SmallCaps)
        {
            Flag("smallCaps", SmallCaps);
        }

        if (Math.Abs((Spacing ?? 0) - (old.Spacing ?? 0)) > 0.06)
        {
            rPr.Drop("spacing");
            if (Spacing is { } space)
            {
                rPr.SetRun("spacing", new XAttribute(W + "val", ToTwips(space)));
            }
        }

        void Flag(string name, bool? value)
        {
            rPr.Drop(name);
            if (value is { } on)
            {
                rPr.SetRun(name, on ? Array.Empty<object>() : new object[] { new XAttribute(W + "val", "0") });
            }
        }
    }
}

/// <summary>Định dạng đoạn văn, tính bằng điểm; null là để kiểu quyết định.</summary>
internal sealed record DocxParagraphFormat
{
    /// <summary>"left", "center", "right" hoặc "justify".</summary>
    public string? Align { get; init; }

    /// <summary>Giãn dòng: "a" (theo dòng, 240 là dòng đơn), "e" (đúng bằng) hoặc "l" (ít nhất), kèm số như trong file.</summary>
    public string? Line { get; init; }

    public double? Before { get; init; }

    public double? After { get; init; }

    public double? Left { get; init; }

    public double? Right { get; init; }

    /// <summary>Dòng đầu so với cả đoạn; âm là thụt treo.</summary>
    public double? First { get; init; }

    public static DocxParagraphFormat Read(XElement? pPr)
    {
        var (spacing, indent) = (pPr?.Element(W + "spacing"), pPr?.Element(W + "ind"));
        return new DocxParagraphFormat
        {
            Align = pPr?.Element(W + "jc").Val() switch
            {
                null => null,
                "center" => "center",
                "right" or "end" => "right",
                "both" or "distribute" => "justify",
                _ => "left",
            },
            Line = Number(spacing.Val("line")) is { } line ? (spacing.Val("lineRule") switch { "exact" => "e", "atLeast" => "l", _ => "a" }) + DocxNames.Text(line) : null,
            Before = spacing.Val("beforeAutospacing") is "1" or "true" ? 14 : Twips(spacing.Val("before")),
            After = spacing.Val("afterAutospacing") is "1" or "true" ? 14 : Twips(spacing.Val("after")),
            Left = Twips(indent.Val("left") ?? indent.Val("start")),
            Right = Twips(indent.Val("right") ?? indent.Val("end")),
            First = Twips(indent.Val("hanging")) is { } hanging ? -hanging : Twips(indent.Val("firstLine")),
        };
    }

    public DocxParagraphFormat Over(DocxParagraphFormat below) => new()
    {
        Align = Align ?? below.Align,
        Line = Line ?? below.Line,
        Before = Before ?? below.Before,
        After = After ?? below.After,
        Left = Left ?? below.Left,
        Right = Right ?? below.Right,
        First = First ?? below.First,
    };

    public string ToCss()
    {
        var css = new StringBuilder();
        if (Align is not null)
        {
            css.Append("text-align:").Append(Align).Append(';');
        }

        if (Line is { } line && Number(line[1..]) is { } value)
        {
            css.Append(line[0] switch
            {
                'a' => $"--k:{DocxNames.Text(value / 240)};line-height:calc(var(--k) * var(--f));",
                'e' => $"line-height:{DocxNames.Text(value / 20)}pt;",
                _ => $"line-height:max({DocxNames.Text(value / 20)}pt, 1.17em);",
            });
        }

        Add("margin-top", Before);
        Add("margin-bottom", After);
        Add("margin-left", Left);
        Add("margin-right", Right);
        Add("text-indent", First);
        return css.ToString();

        void Add(string name, double? points)
        {
            if (points is { } p)
            {
                css.Append(name).Append(':').Append(DocxNames.Text(p)).Append("pt;");
            }
        }
    }

    public void Write(XElement pPr, DocxParagraphFormat old)
    {
        if (Align != old.Align)
        {
            pPr.Drop("jc");
            if (Align is not null)
            {
                pPr.SetParagraph("jc", new XAttribute(W + "val", Align == "justify" ? "both" : Align));
            }
        }

        if (Line != old.Line || !Same(Before, old.Before) || !Same(After, old.After))
        {
            var spacing = new XElement(pPr.Element(W + "spacing") ?? new XElement(W + "spacing"));
            if (!Same(Before, old.Before))
            {
                Remove(spacing, "beforeAutospacing", "beforeLines");
                spacing.SetAttributeValue(W + "before", Before is { } before ? ToTwips(before) : null);
            }

            if (!Same(After, old.After))
            {
                Remove(spacing, "afterAutospacing", "afterLines");
                spacing.SetAttributeValue(W + "after", After is { } after ? ToTwips(after) : null);
            }

            if (Line != old.Line)
            {
                spacing.SetAttributeValue(W + "line", Line?[1..]);
                spacing.SetAttributeValue(W + "lineRule", Line?[0] switch { 'a' => "auto", 'e' => "exact", 'l' => "atLeast", _ => null });
            }

            Replace("spacing", spacing);
        }

        if (!Same(Left, old.Left) || !Same(Right, old.Right) || !Same(First, old.First))
        {
            var indent = new XElement(pPr.Element(W + "ind") ?? new XElement(W + "ind"));
            if (!Same(Left, old.Left))
            {
                Remove(indent, "start", "leftChars", "startChars");
                indent.SetAttributeValue(W + "left", Left is { } left ? ToTwips(left) : null);
            }

            if (!Same(Right, old.Right))
            {
                Remove(indent, "end", "rightChars", "endChars");
                indent.SetAttributeValue(W + "right", Right is { } right ? ToTwips(right) : null);
            }

            if (!Same(First, old.First))
            {
                Remove(indent, "firstLine", "firstLineChars", "hanging", "hangingChars");
                if (First is { } first)
                {
                    indent.SetAttributeValue(W + (first < 0 ? "hanging" : "firstLine"), ToTwips(Math.Abs(first)));
                }
            }

            Replace("ind", indent);
        }

        void Replace(string name, XElement value)
        {
            pPr.Drop(name);
            if (value.HasAttributes)
            {
                pPr.SetParagraph(name, value.Attributes());
            }
        }
    }

    // Trình duyệt làm tròn số đo, lệch một chút không phải là người dùng đã sửa.
    private static bool Same(double? a, double? b) => a is { } x && b is { } y ? Math.Abs(x - y) < 0.06 : a is null && b is null;

    private static void Remove(XElement element, params string[] names)
    {
        foreach (var name in names)
        {
            element.SetAttributeValue(W + name, null);
        }
    }
}
