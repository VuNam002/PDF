using PdfTricc.UI.Themes;

namespace PdfTricc.Features.Conversion.Pages;

public enum ConvertState
{
    /// <summary>Đang đếm số trang.</summary>
    Reading,
    Ready,

    /// <summary>Có mật khẩu, hoặc cấm sao chép nên cần mật khẩu chủ sở hữu.</summary>
    Locked,
    Waiting,
    Running,
    Done,
    Failed,
}

/// <summary>Một file trong danh sách chuyển đổi.</summary>
public sealed partial class ConvertItem(string path) : ObservableObject
{
    [ObservableProperty]
    private bool _isChecked = true;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(PagesText))]
    private int? _pageCount;

    /// <summary>Để trống là từ trang đầu.</summary>
    [ObservableProperty]
    private string _from = string.Empty;

    /// <summary>Để trống là tới trang cuối.</summary>
    [ObservableProperty]
    private string _to = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsDone))]
    [NotifyPropertyChangedFor(nameof(IsLocked))]
    [NotifyPropertyChangedFor(nameof(IsIdle))]
    [NotifyPropertyChangedFor(nameof(StatusIcon))]
    [NotifyPropertyChangedFor(nameof(StatusColor))]
    private ConvertState _state = ConvertState.Reading;

    [ObservableProperty]
    private string _statusText = "Đang đọc file…";

    public string Path { get; } = path;

    public string Name => System.IO.Path.GetFileName(Path);

    public string PagesText => PageCount?.ToString() ?? "–";

    /// <summary>File hoặc thư mục (khi ra nhiều ảnh) của lần chuyển gần nhất.</summary>
    public string? Output { get; private set; }

    /// <summary>Chỉ nhớ trong lúc phần mềm đang mở.</summary>
    public string? Password { get; set; }

    public bool IsDone => State == ConvertState.Done;

    public bool IsLocked => State == ConvertState.Locked;

    /// <summary>Không nằm trong lượt đang chạy: sửa được khoảng trang, bỏ được khỏi danh sách.</summary>
    public bool IsIdle => State is not (ConvertState.Waiting or ConvertState.Running);

    public string StatusIcon => State switch
    {
        ConvertState.Done => LucideIcons.CircleCheck,
        ConvertState.Failed => LucideIcons.CircleX,
        ConvertState.Locked => LucideIcons.LockKeyhole,
        ConvertState.Reading or ConvertState.Running => LucideIcons.LoaderCircle,
        ConvertState.Waiting => LucideIcons.Clock,
        _ => LucideIcons.CircleDashed,
    };

    public Color StatusColor => State switch
    {
        ConvertState.Done => ShadcnColors.AccentEmerald,
        ConvertState.Failed => ShadcnColors.AccentRed,
        ConvertState.Locked => ShadcnColors.AccentAmber,
        ConvertState.Ready => ShadTheme.Current(ShadToken.MutedForeground),
        _ => ShadcnColors.AccentSky,
    };

    public void Set(ConvertState state, string text) => (State, StatusText) = (state, text);

    public void Finish(string output)
    {
        Output = output;
        Set(ConvertState.Done, "Đã chuyển xong");
        IsChecked = false; // bấm Chuyển lần nữa thì chỉ còn các file chưa xong
    }

    public void ShowPages(int count)
    {
        PageCount = count;
        From = From.Length == 0 ? "1" : From;
        To = To.Length == 0 ? count.ToString() : To;
    }
}
