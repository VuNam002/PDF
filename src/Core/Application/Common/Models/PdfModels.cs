namespace PdfTricc.Application.Common.Models;

public enum PdfOpenStatus
{
    Success,

    /// <summary>Cần mật khẩu, hoặc mật khẩu vừa nhập không đúng.</summary>
    PasswordRequired,

    /// <summary>Không phải PDF hoặc file hỏng.</summary>
    Corrupted,

    /// <summary>File dùng kiểu mã hoá không hỗ trợ.</summary>
    UnsupportedSecurity,

    /// <summary>Không đọc được file từ đĩa (không tồn tại, không có quyền, quá lớn).</summary>
    Unreadable,
}

public enum PdfSaveStatus
{
    Success,

    /// <summary>File đích đang mở ở chương trình khác.</summary>
    FileInUse,

    DiskFull,

    /// <summary>Không có quyền ghi vào thư mục, hoặc file đích chỉ đọc.</summary>
    AccessDenied,

    Failed,
}

public sealed record PdfOpenResult(PdfOpenStatus Status, IPdfDocument? Document = null);

public readonly record struct PdfPageSize(double Width, double Height);
