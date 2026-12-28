using System.Text;
using PdfTricc.Application.Common.Interfaces;
using PdfTricc.Application.Common.Models;
using PdfTricc.Features.Editor.Services;
using PdfTricc.Features.Editor.Views;
using PdfTricc.UI.Controls;

namespace PdfTricc.Features.Editor.Pages;

/// <summary>Đặt, đổi, gỡ mật khẩu. Luôn ghi ra một file khác, file đang mở giữ nguyên.</summary>
public sealed partial class EditorPageViewModel
{
    [RelayCommand]
    private async Task ProtectAsync()
    {
        if (IsBusy || !await CommitTextAsync() || !await licenseDialog.AllowAsync()
            || !await EnsureAsync("File đang được bảo vệ", "Nhập mật khẩu chủ sở hữu để đổi hoặc gỡ mật khẩu.", d => d.CanChangeProtection))
        {
            return;
        }

        await RunBusyAsync(ProtectCoreAsync, "Không đặt được mật khẩu");
    }

    private async Task ProtectCoreAsync()
    {
        if (Document is not { } document)
        {
            return;
        }

        var (answer, protection) = await AskProtectionAsync(document.IsProtected);
        if (answer == FormAnswer.Cancel || (document.IsSigned && !await AppNavigator.ConfirmAsync(
            "File đã được ký số", "Chữ ký số sẽ mất hiệu lực trong bản mới. File đang mở không đổi.", "Vẫn lưu", "Huỷ", kind: MessageKind.Signature)))
        {
            return;
        }

        // Không cho ghi vào chính file đang mở: lần Lưu sau sẽ âm thầm đưa mật khẩu cũ trở lại.
        if (await PickCopyPathAsync(protection is null ? "_khong-mat-khau" : "_co-mat-khau") is not { } path)
        {
            return;
        }

        var status = await document.SaveProtectedAsync(path, protection);
        if (status == PdfSaveStatus.Success)
        {
            Toast.Show(ToastKind.Success, protection is null ? "Đã lưu bản không mật khẩu" : "Đã lưu bản có mật khẩu", Path.GetFileName(path), 8000, "Mở thư mục", () => PdfExporter.ShowInFolder(path));
        }
        else
        {
            ShowSaveError(status);
        }
    }

    /// <summary>Hỏi tới khi nhập đúng hoặc huỷ. <see cref="FormAnswer.Remove"/> là gỡ mật khẩu.</summary>
    private async Task<(FormAnswer Answer, PdfProtection? Protection)> AskProtectionAsync(bool isProtected)
    {
        var (open, again, owner, print, copy, edit) = (string.Empty, string.Empty, string.Empty, true, true, true);
        while (true)
        {
            var openInput = new Input { IsPassword = true, Text = open, Placeholder = "Để trống nếu ai cũng được mở" };
            var againInput = new Input { IsPassword = true, Text = again };
            var ownerInput = new Input { IsPassword = true, Text = owner, Placeholder = "Bắt buộc nếu cấm một việc bên dưới" };
            var printBox = new ShadCheckbox { Text = "In", IsChecked = print };
            var copyBox = new ShadCheckbox { Text = "Sao chép nội dung", IsChecked = copy };
            var editBox = new ShadCheckbox { Text = "Chỉnh sửa", IsChecked = edit };
            var answer = await FormDialog.ShowAsync(isProtected ? "Đổi mật khẩu" : "Đặt mật khẩu",
                "Lưu thành một file mới, file đang mở giữ nguyên. Quên mật khẩu thì không lấy lại được.", "Lưu thành file mới", isProtected ? "Gỡ mật khẩu" : null,
                ("Mật khẩu mở file", openInput), ("Nhập lại mật khẩu mở file", againInput), ("Mật khẩu chủ sở hữu (có đủ quyền)", ownerInput),
                ("Người mở file được phép", new VerticalStackLayout { Children = { printBox, copyBox, editBox } }));
            if (answer != FormAnswer.Accept)
            {
                return (answer, null);
            }

            (open, again, owner) = (openInput.Text ?? string.Empty, againInput.Text ?? string.Empty, ownerInput.Text ?? string.Empty);
            (print, copy, edit) = (printBox.IsChecked, copyBox.IsChecked, editBox.IsChecked);
            var protection = new PdfProtection(open, owner, print, copy, edit);
            var problem = open != again ? "Hai lần nhập mật khẩu mở file không giống nhau."
                : open.Length == 0 && owner.Length == 0 ? "Hãy nhập ít nhất một mật khẩu."
                : !protection.AllowsAll && owner.Length == 0 ? "Muốn cấm in, sao chép hoặc chỉnh sửa thì phải có mật khẩu chủ sở hữu."
                : protection.AllowsAll && open.Length == 0 ? "Chưa có gì để bảo vệ: hãy nhập mật khẩu mở file, hoặc bỏ chọn việc muốn cấm."
                : !protection.AllowsAll && open == owner ? "Mật khẩu chủ sở hữu phải khác mật khẩu mở file, nếu không thì việc cấm không có tác dụng."
                : IsTooLong(open) || IsTooLong(owner) ? "Mật khẩu quá dài. Hãy dùng tối đa khoảng 40 ký tự."
                : null;
            if (problem is null)
            {
                return (answer, protection);
            }

            Toast.Warning("Chưa đặt được mật khẩu", problem);
        }

        static bool IsTooLong(string password) => Encoding.UTF8.GetByteCount(password.Normalize(NormalizationForm.FormKC)) > PdfProtection.MaxPasswordBytes;
    }
}
