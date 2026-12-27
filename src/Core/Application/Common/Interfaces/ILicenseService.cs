namespace PdfTricc.Application.Common.Interfaces;

public enum LicenseKind
{
    Trial,
    Licensed,
    Expired,
}

/// <param name="Until">Ngày cuối dùng được; null là vĩnh viễn, hoặc đã hết hạn mà chưa từng kích hoạt.</param>
/// <param name="DaysLeft">Số ngày còn lại, tính cả hôm nay; chỉ có nghĩa khi <paramref name="Until"/> khác null.</param>
public sealed record LicenseState(LicenseKind Kind, DateOnly? Until, int DaysLeft);

public enum ActivationResult
{
    Success,
    Invalid,
    OtherMachine,
    Expired,
}

/// <summary>Bản quyền: dùng thử 14 ngày, sau đó cần mã kích hoạt cấp riêng cho máy này.</summary>
public interface ILicenseService
{
    LicenseState State { get; }

    /// <summary>Được sửa, lưu và chuyển đổi. false thì chỉ còn xem và in.</summary>
    bool CanUse { get; }

    /// <summary>Mã máy, khách gửi cho người bán để nhận mã kích hoạt.</summary>
    string MachineCode { get; }

    /// <summary>Vừa kích hoạt xong.</summary>
    event EventHandler? Changed;

    ActivationResult Activate(string code);
}
