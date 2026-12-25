namespace PdfTricc.Infrastructure.Pdf;

/// <summary>
/// Một thao tác sửa hoàn tác được (BR10). PDFium không có sẵn hoàn tác nên mỗi thao tác tự biết cách đảo lại chính nó.
/// Cả hai hàm chạy khi đang giữ <see cref="PdfiumEngine.Gate"/>; nếu ném lỗi thì phải để file như trước khi gọi.
/// </summary>
internal abstract class PdfiumEdit : IDisposable
{
    /// <summary>Thực hiện, hoặc làm lại sau khi đã hoàn tác.</summary>
    public abstract void Apply(IntPtr document);

    public abstract void Revert(IntPtr document);

    /// <summary>Gọi khi bước này bị bỏ khỏi lịch sử, hoặc ngay trước khi đóng file.</summary>
    public virtual void Dispose()
    {
    }
}
