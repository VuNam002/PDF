namespace PdfTricc.Application.Common.Models;

/// <summary>Mật khẩu và quyền sẽ đặt cho file.</summary>
/// <param name="OpenPassword">Phải nhập mới mở được file; rỗng là ai cũng mở được.</param>
/// <param name="OwnerPassword">Có đủ quyền và đổi được bảo vệ; rỗng thì mật khẩu mở file có luôn quyền này. Cấm việc gì thì bắt buộc phải có.</param>
public sealed record PdfProtection(string OpenPassword, string OwnerPassword, bool AllowPrint = true, bool AllowCopy = true, bool AllowEdit = true)
{
    /// <summary>Chuẩn PDF chỉ tính bấy nhiêu byte UTF-8 đầu tiên.</summary>
    public const int MaxPasswordBytes = 127;

    public bool AllowsAll => AllowPrint && AllowCopy && AllowEdit;
}
