using System.Globalization;
using PdfTricc.Application.Common.Interfaces;
using PdfTricc.Application.Common.Models;
using PdfTricc.Features.Home.Services;
using PdfTricc.UI.Controls;
using PdfTricc.UI.Themes;

namespace PdfTricc.Features.Home.Pages;

/// <param name="Size">null là file không còn ở chỗ cũ.</param>
public sealed record RecentRow(RecentFile File, long? Size)
{
    private static readonly CultureInfo Vietnamese = CultureInfo.GetCultureInfo("vi-VN");

    public string Path => File.Path;

    public string Icon => System.IO.Path.GetExtension(File.Path).Equals(".docx", StringComparison.OrdinalIgnoreCase) ? AppIcons.Word : AppIcons.Pdf;

    public string Name => System.IO.Path.GetFileName(File.Path);

    public string OpenedText => File.Opened.ToString("dd/MM/yyyy HH:mm", Vietnamese);

    public string SizeText => Size switch
    {
        null => "Không tìm thấy",
        < 1_048_576 => (Size.Value / 1024.0).ToString("0.## 'KB'", Vietnamese),
        _ => (Size.Value / 1_048_576.0).ToString("0.## 'MB'", Vietnamese),
    };
}

/// <summary>Trang chủ: file gần đây, lối vào màn chỉnh sửa và màn chuyển đổi.</summary>
public sealed partial class HomePageViewModel(
    IAppNavigator appNavigator, AppTabs tabs, ConvertPageViewModel convert, RecentFiles recent, IAppInfoService appInfo, SettingsDialog settings, ILicenseService license, LicenseDialog licenseDialog)
    : BaseViewModel(appNavigator)
{
    private const int PageSize = 10;

    private IReadOnlyList<RecentRow> _all = [];
    private IReadOnlyList<RecentRow> _matched = []; // đã lọc theo ô tìm

    /// <summary>File gần đây của trang đang xem.</summary>
    [ObservableProperty]
    private IReadOnlyList<RecentRow> _files = [];

    /// <summary>Trang đang xem, tính từ 1.</summary>
    [ObservableProperty]
    private int _page = 1;

    [ObservableProperty]
    private int _pageCount = 1;

    /// <summary>Ví dụ "11–20 trong 37 file".</summary>
    public string RangeText => _matched.Count == 0 ? string.Empty : $"{(Page - 1) * PageSize + 1}–{Math.Min(Page * PageSize, _matched.Count)} trong {_matched.Count} file";

    [ObservableProperty]
    private string _search = string.Empty;

    public bool HasRecent => recent.Items.Count > 0;

    partial void OnSearchChanged(string value) => Filter(toFirst: true);

    partial void OnPageChanged(int value) => ShowPage();

    // ---- Bản quyền ----

    public string LicenseText => licenseDialog.Summary;

    /// <summary>Còn dài hạn thì không nhắc.</summary>
    public bool ShowsLicense => license.State is { Kind: not LicenseKind.Licensed } or { Until: not null, DaysLeft: <= 15 };

    [RelayCommand]
    private Task ActivateAsync() => licenseDialog.ShowAsync();

    private void OnLicenseChanged(object? sender, EventArgs e)
    {
        OnPropertyChanged(nameof(LicenseText));
        OnPropertyChanged(nameof(ShowsLicense));
    }

    public override async Task OnAppearingAsync()
    {
        await base.OnAppearingAsync();
        license.Changed -= OnLicenseChanged;
        license.Changed += OnLicenseChanged;
        OnLicenseChanged(this, EventArgs.Empty);
        recent.Changed -= OnRecentChanged;
        recent.Changed += OnRecentChanged;
        await LoadRecentAsync();
    }

    public override Task OnDisappearingAsync()
    {
        recent.Changed -= OnRecentChanged;
        return base.OnDisappearingAsync();
    }

    private void OnRecentChanged(object? sender, EventArgs e) => LoadRecentAsync().FireAndForget();

    private async Task LoadRecentAsync()
    {
        var items = recent.Items;
        var rows = await Task.Run(() => items.Select(i => new RecentRow(i, SizeOf(i.Path))).ToList()); // ổ mạng có thể trả lời chậm
        if (ReferenceEquals(items, recent.Items))
        {
            _all = rows;
            Filter(toFirst: false);
        }
    }

    private static long? SizeOf(string path)
    {
        try
        {
            var file = new FileInfo(path);
            return file.Exists ? file.Length : null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            return null;
        }
    }

    // Gõ không dấu vẫn tìm ra tên có dấu.
    private void Filter(bool toFirst)
    {
        _matched = string.IsNullOrWhiteSpace(Search)
            ? _all
            : [.. _all.Where(r => CultureInfo.InvariantCulture.CompareInfo.IndexOf(r.Name, Search.Trim(), CompareOptions.IgnoreCase | CompareOptions.IgnoreNonSpace) >= 0)];
        PageCount = Math.Max(1, (_matched.Count + PageSize - 1) / PageSize);
        var page = toFirst ? 1 : Math.Min(Page, PageCount); // vừa bỏ file cuối của trang cuối thì lùi một trang
        if (page != Page)
        {
            Page = page; // tự gọi ShowPage
        }
        else
        {
            ShowPage();
        }
    }

    private void ShowPage()
    {
        Files = [.. _matched.Skip((Page - 1) * PageSize).Take(PageSize)];
        OnPropertyChanged(nameof(RangeText));
    }

    // ---- Mở ----

    [RelayCommand]
    private Task OpenAsync() => IsBusy ? Task.CompletedTask : tabs.PickAndOpenAsync();

    [RelayCommand]
    private Task NewFileAsync() => IsBusy ? Task.CompletedTask : tabs.NewFileAsync();

    [RelayCommand]
    private Task NewWordAsync() => IsBusy ? Task.CompletedTask : tabs.NewWordAsync();

    [RelayCommand]
    private Task OpenWordAsync() => IsBusy ? Task.CompletedTask : tabs.PickWordAsync();

    public Task OpenFilesAsync(IReadOnlyList<string> paths) => IsBusy ? Task.CompletedTask : tabs.OpenFilesAsync(paths);

    [RelayCommand]
    private async Task OpenRecentAsync(RecentRow row)
    {
        if (row.Size is null && !File.Exists(row.Path))
        {
            Toast.Show(ToastKind.Warning, "Không tìm thấy file", $"“{row.Name}” đã bị xoá, đổi tên hoặc chuyển chỗ.", 8000, "Bỏ khỏi danh sách", () => recent.Remove([row.Path]));
            return;
        }

        await OpenFilesAsync([row.Path]);
    }

    public void RemoveRecent(IReadOnlyCollection<string> paths) => recent.Remove(paths);

    [RelayCommand]
    private void OpenSettings() => settings.Show();

    [RelayCommand]
    private Task AboutAsync() => AppNavigator.ShowAlertAsync(AppConstants.AppName, $"Tác giả: {AppConstants.Author}\nPhần mềm chỉnh sửa PDF, phiên bản {appInfo.Version}", "Đóng", MessageKind.About);

    // ---- Chuyển đổi ----

    public ConvertPageViewModel Converter => convert;

    [RelayCommand]
    private Task ConvertAsync(ConvertKind kind) => convert.ShowAsync(kind);
}
