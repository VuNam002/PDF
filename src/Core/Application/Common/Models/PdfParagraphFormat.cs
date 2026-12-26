namespace PdfTricc.Application.Common.Models;

public enum PdfAlign
{
    Left,
    Center,
    Right,

    /// <summary>Đều hai bên, trừ dòng cuối đoạn.</summary>
    Justify,
}

public enum PdfList
{
    None,
    Bullet,
    Number,
}

/// <summary>Kiểu của cả đoạn; null là giữ nguyên.</summary>
/// <param name="Spacing">Giãn dòng tính như Word: 1 là dòng đơn.</param>
public sealed record PdfParagraphFormat(PdfAlign? Align = null, double? Spacing = null, PdfList? List = null)
{
    /// <summary>Khoảng cách hai đường chân chữ khi giãn dòng đơn, theo cỡ chữ.</summary>
    public const double Single = 1.15;

    public PdfParagraphFormat Then(PdfParagraphFormat next) => new(next.Align ?? Align, next.Spacing ?? Spacing, next.List ?? List);
}
