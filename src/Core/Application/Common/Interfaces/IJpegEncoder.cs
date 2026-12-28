namespace PdfTricc.Application.Common.Interfaces;

/// <summary>Nén ảnh JPEG. Gọi được cùng lúc từ nhiều luồng nền.</summary>
public interface IJpegEncoder
{
    /// <param name="pixels">Xám (1 byte) hoặc BGRX (4 byte) mỗi điểm, từ trên xuống, các hàng liền nhau.</param>
    /// <param name="quality">Từ 0 tới 1.</param>
    byte[] Encode(byte[] pixels, int width, int height, bool isGray, double quality);
}
