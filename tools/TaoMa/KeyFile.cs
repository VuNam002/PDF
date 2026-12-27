using System.Security.Cryptography;

namespace PdfTricc.TaoMa;

/// <summary>Khoá bí mật để ký mã, đặt ngoài thư mục mã nguồn để không lọt lên GitHub.</summary>
internal static class KeyFile
{
    public static string Folder { get; } = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "N_PDF-ban-quyen");

    public static string FullPath { get; } = Path.Combine(Folder, "khoa-bi-mat.pem");

    public static ECDsa Load()
    {
        var key = ECDsa.Create();
        key.ImportFromPem(File.ReadAllText(FullPath));
        return key;
    }

    /// <summary>Không bao giờ ghi đè: mất khoá cũ thì mọi mã đã cấp không gia hạn được nữa.</summary>
    public static void Create()
    {
        Directory.CreateDirectory(Folder);
        using var key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        using var stream = new FileStream(FullPath, FileMode.CreateNew);
        using var writer = new StreamWriter(stream);
        writer.Write(key.ExportPkcs8PrivateKeyPem());
    }

    public static string PublicKey(ECDsa key) => Convert.ToBase64String(key.ExportSubjectPublicKeyInfo());
}
