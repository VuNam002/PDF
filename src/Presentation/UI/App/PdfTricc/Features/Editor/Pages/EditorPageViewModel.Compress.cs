using PdfTricc.Application.Common.Interfaces;
using PdfTricc.Application.Common.Models;
using PdfTricc.Features.Editor.Services;
using PdfTricc.Features.Editor.Views;
using PdfTricc.UI.Controls;

namespace PdfTricc.Features.Editor.Pages;

/// <summary>Giảm dung lượng. Luôn ghi ra một file khác, file đang mở giữ nguyên.</summary>
public sealed partial class EditorPageViewModel
{
    private static readonly PdfCompression[] CompressionLevels = [PdfCompression.Balanced, PdfCompression.Smallest, PdfCompression.Print, PdfCompression.Lossless];

    private static readonly JpegEncoder Jpeg = new();

    [RelayCommand]
    private async Task CompressAsync()
    {
        if (IsBusy || !await CommitTextAsync() || !await licenseDialog.AllowAsync()
            || !await EnsureAsync("File đang được bảo vệ", "Nhập mật khẩu chủ sở hữu để giảm dung lượng file này.", d => d.CanChangeProtection))
        {
            return;
        }

        await RunBusyAsync(CompressCoreAsync, "Không giảm được dung lượng");
    }

    private async Task CompressCoreAsync()
    {
        if (Document is not { } document)
        {
            return;
        }

        var level = FormDialog.Choice(0, "Vừa: xem và in thường (ảnh 150 dpi)", "Nhỏ nhất: chỉ xem trên màn hình (96 dpi)", "In đẹp (ảnh 220 dpi)", "Giữ nguyên chất lượng ảnh");
        if (await FormDialog.ShowAsync("Giảm dung lượng", "Lưu thành một file mới, file đang mở giữ nguyên. File nhiều ảnh, bản scan màu giảm được nhiều nhất.", "Tiếp tục", null, ("Mức giảm", level)) != FormAnswer.Accept
            || !await AllowPlainCopyAsync(document)
            || await CompressWithProgressAsync(document, CompressionLevels[Math.Max(0, level.SelectedIndex)]) is not { } result)
        {
            return;
        }

        if (!result.IsWorthwhile)
        {
            Toast.Info("File đã gọn sẵn", "Không giảm thêm được đáng kể nên không tạo file mới.");
            return;
        }

        var sizes = $"{SizeText(result.Before)} còn {SizeText(result.Content.Length)}, giảm {100 - 100.0 * result.Content.Length / result.Before:0}%";
        if (await PickCopyPathAsync("_nhe") is not { } path)
        {
            return;
        }

        var status = await engine.WriteAsync(path, result.Content);
        if (status == PdfSaveStatus.Success)
        {
            Toast.Show(ToastKind.Success, "Đã lưu bản nhẹ hơn", sizes, 8000, "Mở thư mục", () => PdfExporter.ShowInFolder(path));
        }
        else
        {
            ShowSaveError(status);
        }
    }

    /// <summary>Bản nén không giữ được chữ ký số và mật khẩu: hỏi trước.</summary>
    private async Task<bool> AllowPlainCopyAsync(IPdfDocument document) =>
        (!document.IsSigned || await AppNavigator.ConfirmAsync("File đã được ký số", "Chữ ký số sẽ mất hiệu lực trong bản mới. File đang mở không đổi.", "Vẫn làm", "Huỷ", kind: MessageKind.Signature))
        && (!document.IsProtected || await AppNavigator.ConfirmAsync("File đang có mật khẩu", "Bản mới sẽ không có mật khẩu và ai cũng mở được. Muốn đặt lại thì mở bản mới rồi bấm Mật khẩu.", "Vẫn làm", "Huỷ", kind: MessageKind.Password));

    private static Task<PdfCompressed?> CompressWithProgressAsync(IPdfDocument document, PdfCompression level) =>
        WithProgressAsync("Đang giảm dung lượng…", (progress, cancel) => document.CompressAsync(level, Jpeg, progress, cancel));

    /// <summary>Làm một việc lâu, có thanh tiến độ và nút Huỷ. null là người dùng huỷ.</summary>
    private static async Task<T?> WithProgressAsync<T>(string title, Func<IProgress<double>, CancellationToken, Task<T>> work) where T : class
    {
        using var cancel = new CancellationTokenSource();
        var bar = new ProgressBar { Progress = 0 };
        var stop = new ShadButton { Text = "Huỷ", Variant = ButtonVariant.Outline };
        var handle = ShadDialog.Show(bar, title, null, stop, width: 420, dismissOnOutside: false);
        stop.Clicked += (_, _) => handle?.Close();
        if (handle is not null)
        {
            handle.Closed += (_, _) =>
            {
                if (!cancel.IsCancellationRequested)
                {
                    cancel.Cancel();
                }
            };
        }

        try
        {
            var result = await work(new Progress<double>(value => bar.Progress = Math.Max(bar.Progress, value)), cancel.Token);
            return cancel.IsCancellationRequested ? null : result;
        }
        catch (OperationCanceledException)
        {
            return null;
        }
        finally
        {
            handle?.Close();
        }
    }

    /// <summary>Hỏi nơi lưu một bản khác của file đang mở; không cho chọn file nào đang mở trong phần mềm. null là huỷ.</summary>
    private async Task<string?> PickCopyPathAsync(string suffix)
    {
        var current = CurrentPath!;
        var suggested = PdfExporter.FreePath(Path.GetDirectoryName(current)!, Path.GetFileNameWithoutExtension(current) + suffix, ".pdf");
        while (await SavePdfDialog.ShowAsync(Path.GetDirectoryName(suggested)!, Path.GetFileName(suggested)) is { } path)
        {
            if (!IsOriginal(path) && !string.Equals(Path.GetFullPath(path), Path.GetFullPath(current), StringComparison.OrdinalIgnoreCase) && tabs.Find(path) is null)
            {
                return path;
            }

            suggested = path;
            Toast.Warning("Chọn tên khác", $"“{Path.GetFileName(path)}” đang mở trong phần mềm.");
        }

        return null;
    }

    private static string SizeText(long bytes) =>
        bytes < 1_000_000 ? (bytes / 1000.0).ToString("0.# KB", Vietnamese) : (bytes / 1_000_000.0).ToString("0.## MB", Vietnamese);
}
