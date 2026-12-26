namespace PdfTricc.Common;

public static class AppConstants
{
    /// <summary>Tên hiển thị ở tiêu đề cửa sổ, thanh bên và breadcrumb. Đổi tên ứng dụng chỉ cần sửa ở đây.</summary>
    public const string AppName = "N_PDF";

    /// <summary>Mã để thanh taskbar nhận ra app. Lối tắt trong bộ cài (PdfTricc.wxs) phải dùng cùng mã, không thì ghim vào taskbar sẽ ra hai nút.</summary>
    public const string TaskbarId = "VuHaNam.PDF";

    /// <summary>Tác giả phần mềm, hiện ở trang chủ, thanh bên, Cài đặt và Giới thiệu.</summary>
    public const string Author = "Vũ Hà Nam";

    /// <summary>Chữ viết tắt trên ảnh đại diện ở chân thanh bên.</summary>
    public const string AppInitials = "P";

    public const string AppSettingsFileName = "appsettings.json";
    public const string AppSettingsSection = "AppSettings";
    public const string DefaultLogFolder = "Logs";
}
