using System.Text;
using PdfTricc.Application.Common.Models;
using static PdfTricc.Infrastructure.Pdf.PdfiumNative;

namespace PdfTricc.Infrastructure.Pdf;

/// <summary>Mục lục và file đính kèm: chỉ đọc.</summary>
internal sealed partial class PdfiumDocument
{
    private const int MaxOutlineDepth = 32;
    private const int MaxOutlineItems = 20_000;

    public Task<IReadOnlyList<PdfOutlineItem>> ReadOutlineAsync() => ReadAsync<IReadOnlyList<PdfOutlineItem>>(() =>
    {
        var items = new List<PdfOutlineItem>();
        var seen = new HashSet<IntPtr>(); // file hỏng có thể có mục trỏ vòng lại chính nó
        Collect(IntPtr.Zero, 0);
        return items;

        void Collect(IntPtr parent, int level)
        {
            for (var mark = FPDFBookmark_GetFirstChild(handle, parent);
                 mark != IntPtr.Zero && items.Count < MaxOutlineItems && seen.Add(mark);
                 mark = FPDFBookmark_GetNextSibling(handle, mark))
            {
                var at = mark;
                items.Add(new PdfOutlineItem(ReadUnicode((buffer, length) => FPDFBookmark_GetTitle(at, buffer, length)).Trim(), level, TargetPage(at)));
                if (level < MaxOutlineDepth)
                {
                    Collect(at, level + 1);
                }
            }
        }
    });

    private int? TargetPage(IntPtr mark)
    {
        var target = FPDFBookmark_GetDest(handle, mark);
        if (target == IntPtr.Zero && FPDFBookmark_GetAction(mark) is not 0 and var action && FPDFAction_GetType(action) == ActionGoTo)
        {
            target = FPDFAction_GetDest(handle, action);
        }

        // Trang đã chuyển chỗ thì theo chỗ mới; đã xoá thì không còn trong danh sách.
        var physical = target == IntPtr.Zero ? -1 : FPDFDest_GetDestPageIndex(handle, target);
        var page = physical < 0 ? -1 : Array.IndexOf(_order, physical);
        return page < 0 ? null : page;
    }

    public Task<IReadOnlyList<PdfAttachment>> ReadAttachmentsAsync() => ReadAsync<IReadOnlyList<PdfAttachment>>(() =>
    {
        var files = new List<PdfAttachment>();
        for (var i = 0; i < FPDFDoc_GetAttachmentCount(handle); i++)
        {
            var file = FPDFDoc_GetAttachment(handle, i);
            if (file != IntPtr.Zero && FPDFAttachment_GetFile(file, null, 0, out var size) != 0)
            {
                files.Add(new PdfAttachment(i, ReadUnicode((buffer, length) => FPDFAttachment_GetName(file, buffer, length)), size));
            }
        }

        return files;
    });

    public Task<byte[]?> ReadAttachmentAsync(int index) => ReadAsync<byte[]?>(() =>
    {
        var file = index < FPDFDoc_GetAttachmentCount(handle) ? FPDFDoc_GetAttachment(handle, index) : IntPtr.Zero;
        if (file == IntPtr.Zero || FPDFAttachment_GetFile(file, null, 0, out var size) == 0)
        {
            return null;
        }

        var content = new byte[size];
        return size == 0 || FPDFAttachment_GetFile(file, content, size, out _) != 0 ? content : null;
    });

    // Chữ UTF-16 có hai byte 0 ở cuối; gọi lần đầu để biết độ dài.
    private static string ReadUnicode(Func<byte[]?, uint, uint> read)
    {
        var length = read(null, 0);
        if (length <= 2)
        {
            return string.Empty;
        }

        var buffer = new byte[length];
        read(buffer, length);
        return Encoding.Unicode.GetString(buffer, 0, (int)length - 2);
    }
}
