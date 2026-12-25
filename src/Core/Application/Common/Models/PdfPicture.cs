using System.Buffers.Binary;

namespace PdfTricc.Application.Common.Models;

/// <summary>Hình lấy từ một vùng của trang (UC04), 4 byte mỗi điểm ảnh theo thứ tự B, G, R, A.</summary>
/// <param name="Bounds">Chỗ của hình trên trang.</param>
public sealed record PdfPicture(int Width, int Height, byte[] Pixels, PdfRect Bounds)
{
    /// <summary>Ảnh chụp thì đưa thẳng bản nén JPEG vào file; khi đó <see cref="Pixels"/> được phép rỗng.</summary>
    public byte[]? Jpeg { get; init; }

    /// <summary>
    /// Làm trong suốt phần nền sáng (F08). <paramref name="level"/> từ 0 (giữ nguyên nền) tới 100; giấy ngả màu thì cần mức cao hơn.
    /// Nét mờ ở mép được tính lại màu để đặt lên giấy trắng nhìn y như cũ.
    /// </summary>
    public PdfPicture RemoveBackground(int level)
    {
        if (level <= 0)
        {
            return this;
        }

        const double soft = 60;
        var threshold = level * 1.6;
        var result = new byte[Pixels.Length];
        Parallel.For(0, Height, y =>
        {
            for (var i = y * Width * 4; i < (y + 1) * Width * 4; i += 4)
            {
                // Lượng mực: giấy trắng là 0; mực đen và cả mực đỏ đều cao vì có ít nhất một kênh tối.
                var ink = 255 - Math.Min(Pixels[i], Math.Min(Pixels[i + 1], Pixels[i + 2]));
                var alpha = Math.Clamp((ink - threshold) / soft, 0, 1);
                if (alpha <= 0)
                {
                    continue;
                }

                for (var c = 0; c < 3; c++)
                {
                    result[i + c] = (byte)Math.Clamp(255 - (255 - Pixels[i + c]) / alpha, 0, 255);
                }

                result[i + 3] = (byte)(alpha * Pixels[i + 3]);
            }
        });
        return this with { Pixels = result };
    }

    /// <summary>Cắt lấy một phần; <paramref name="part"/> tính theo tỷ lệ 0–1 của hình.</summary>
    public PdfPicture Crop(PdfRect part)
    {
        var left = Math.Clamp((int)Math.Round(part.X * Width), 0, Width - 1);
        var top = Math.Clamp((int)Math.Round(part.Y * Height), 0, Height - 1);
        var width = Math.Clamp((int)Math.Round(part.Width * Width), 1, Width - left);
        var height = Math.Clamp((int)Math.Round(part.Height * Height), 1, Height - top);
        var result = new byte[width * height * 4];
        for (var y = 0; y < height; y++)
        {
            Pixels.AsSpan(((top + y) * Width + left) * 4, width * 4).CopyTo(result.AsSpan(y * width * 4));
        }

        var (sx, sy) = (Bounds.Width / Width, Bounds.Height / Height);
        return new PdfPicture(width, height, result, new PdfRect(Bounds.X + left * sx, Bounds.Y + top * sy, width * sx, height * sy));
    }

    /// <summary>Ảnh BMP để xem trước, phần trong suốt hiện thành ô caro nhạt.</summary>
    public byte[] ToPreviewBmp()
    {
        const int header = 54;
        var bmp = new byte[header + Pixels.Length];
        bmp[0] = (byte)'B';
        bmp[1] = (byte)'M';
        BinaryPrimitives.WriteInt32LittleEndian(bmp.AsSpan(2), bmp.Length);
        BinaryPrimitives.WriteInt32LittleEndian(bmp.AsSpan(10), header);
        BinaryPrimitives.WriteInt32LittleEndian(bmp.AsSpan(14), 40);
        BinaryPrimitives.WriteInt32LittleEndian(bmp.AsSpan(18), Width);
        BinaryPrimitives.WriteInt32LittleEndian(bmp.AsSpan(22), -Height);
        BinaryPrimitives.WriteInt16LittleEndian(bmp.AsSpan(26), 1);
        BinaryPrimitives.WriteInt16LittleEndian(bmp.AsSpan(28), 32);
        var cell = Math.Max(4, Math.Max(Width, Height) / 50);
        for (var i = 0; i < Pixels.Length; i += 4)
        {
            var (x, y) = (i / 4 % Width, i / 4 / Width);
            var back = (x / cell + y / cell) % 2 == 0 ? 255 : 232;
            var alpha = Pixels[i + 3];
            for (var c = 0; c < 3; c++)
            {
                bmp[header + i + c] = (byte)((Pixels[i + c] * alpha + back * (255 - alpha)) / 255);
            }

            bmp[header + i + 3] = 255;
        }

        return bmp;
    }
}
