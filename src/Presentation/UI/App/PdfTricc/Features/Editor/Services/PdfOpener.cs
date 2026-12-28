using PdfTricc.Application.Common.Interfaces;
using PdfTricc.Application.Common.Models;

namespace PdfTricc.Features.Editor.Services;

/// <summary>Chọn và mở file PDF, hỏi mật khẩu và báo lỗi khi cần. Dùng chung cho trang chủ và màn chỉnh sửa.</summary>
public sealed class PdfOpener(IPdfEngine engine, IAppNavigator navigator)
{
    private static readonly PickOptions Pdf = Options("Mở file PDF", ".pdf");

    public static PickOptions Options(string title, params string[] extensions) => new()
    {
        PickerTitle = title,
        FileTypes = new FilePickerFileType(new Dictionary<DevicePlatform, IEnumerable<string>> { [DevicePlatform.WinUI] = extensions }),
    };

    public static async Task<string?> PickAsync(PickOptions? options = null) => (await FilePicker.Default.PickAsync(options ?? Pdf))?.FullPath;

    public static async Task<IReadOnlyList<string>> PickManyAsync(PickOptions? options = null) =>
        [.. (await FilePicker.Default.PickMultipleAsync(options ?? Pdf) ?? []).OfType<FileResult>().Select(f => f.FullPath)];

    /// <summary>Mở file, hỏi mật khẩu nếu cần. null khi không mở được (đã báo lỗi) hoặc người dùng huỷ.</summary>
    public async Task<IPdfDocument?> OpenAsync(string path)
    {
        var name = Path.GetFileName(path);
        string? password = null;
        while (true)
        {
            var result = await engine.OpenAsync(path, password);
            switch (result.Status)
            {
                case PdfOpenStatus.Success:
                    return result.Document;

                case PdfOpenStatus.PasswordRequired:
                    var error = password is null ? null : "Mật khẩu không đúng. Hãy nhập lại.";
                    password = await navigator.PromptPasswordAsync("File có mật khẩu", $"Nhập mật khẩu để mở “{name}”.", error);
                    if (password is null)
                    {
                        return null;
                    }

                    break;

                case PdfOpenStatus.UnsupportedSecurity:
                    navigator.Toast.Error("Không mở được file", $"“{name}” dùng kiểu bảo vệ mà phần mềm chưa hỗ trợ.");
                    return null;

                case PdfOpenStatus.Unreadable:
                    navigator.Toast.Error("Không đọc được file", $"Kiểm tra “{name}” còn tồn tại và bạn có quyền mở, rồi thử lại.");
                    return null;

                default:
                    navigator.Toast.Error("Không mở được file", $"“{name}” bị hỏng hoặc không phải file PDF.");
                    return null;
            }
        }
    }

    /// <summary>Mở file để lấy nội dung ra. File cấm sao chép thì phải có mật khẩu chủ sở hữu (BR02).</summary>
    public async Task<IPdfDocument?> OpenForCopyAsync(string path)
    {
        var source = await OpenAsync(path);
        string? error = null;
        while (source is { CanCopy: false })
        {
            await source.DisposeAsync();
            var password = await navigator.PromptPasswordAsync("File cấm sao chép", $"“{Path.GetFileName(path)}” không cho sao chép nội dung nên chưa lấy ra được. Nhập mật khẩu chủ sở hữu nếu bạn có.", error);
            if (password is null)
            {
                return null;
            }

            var result = await engine.OpenAsync(path, password);
            if (result.Status is not (PdfOpenStatus.Success or PdfOpenStatus.PasswordRequired))
            {
                navigator.Toast.Error("Không đọc được file", "File đã bị xoá, di chuyển hoặc thay đổi.");
                return null;
            }

            // Sai mật khẩu: giữ lại bản đã đóng chỉ để hỏi tiếp.
            source = result.Document ?? source;
            error = "Mật khẩu chủ sở hữu không đúng. Hãy nhập lại.";
        }

        return source;
    }
}
