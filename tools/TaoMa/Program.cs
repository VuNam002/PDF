using System.Security.Cryptography;
using PdfTricc.Shared.Licensing;

namespace PdfTricc.TaoMa;

internal static class Program
{
    /// <summary>
    /// Không tham số: mở cửa sổ. <c>--tao-khoa file</c>: tạo khoá lần đầu, ghi khoá công khai ra file để dán vào <see cref="LicenseCode.PublicKey"/>.
    /// </summary>
    [STAThread]
    private static int Main(string[] args)
    {
        if (args is ["--tao-khoa", var output])
        {
            if (File.Exists(KeyFile.FullPath))
            {
                return 1;
            }

            KeyFile.Create();
            using var created = KeyFile.Load();
            File.WriteAllText(output, KeyFile.PublicKey(created));
            return 0;
        }

        ApplicationConfiguration.Initialize();
        ECDsa key;
        try
        {
            key = KeyFile.Load();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or CryptographicException or ArgumentException)
        {
            Warn($"Không đọc được khoá bí mật ở:\n{KeyFile.FullPath}\n\nHãy chép bản sao lưu của khoá vào đúng chỗ này rồi mở lại.");
            return 1;
        }

        if (KeyFile.PublicKey(key) != LicenseCode.PublicKey)
        {
            Warn("Khoá bí mật này không đi với khoá công khai trong app, nên mã tạo ra sẽ không dùng được.\nHãy dùng lại đúng khoá ban đầu.");
            return 1;
        }

        using (key)
        {
            System.Windows.Forms.Application.Run(new MainForm(key));
        }

        return 0;
    }

    private static void Warn(string text) => MessageBox.Show(text, "Tạo mã N_PDF", MessageBoxButtons.OK, MessageBoxIcon.Warning);
}
