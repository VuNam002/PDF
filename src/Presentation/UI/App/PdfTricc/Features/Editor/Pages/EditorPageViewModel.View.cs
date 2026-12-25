using PdfTricc.Application.Common.Interfaces;
using PdfTricc.Application.Common.Models;
using PdfTricc.Features.Editor.Services;
using PdfTricc.Features.Editor.Views;

namespace PdfTricc.Features.Editor.Pages;

/// <summary>Khung bên trái trang.</summary>
public enum SidePanel
{
    None,
    Pages,
    Outline,
    Notes,
    Files,
}

/// <summary>Xem trang: khung bên trái, kiểu xếp trang, chuyển trang, tự cuộn, trình chiếu, chụp vùng.</summary>
public sealed partial class EditorPageViewModel
{
    private const double SmallestZoom = 0.25;
    private const double LargestZoom = 4;

    private readonly Stack<int> _visited = new(); // các trang vừa rời đi khi nhảy xa, để quay lại

    [ObservableProperty]
    private SidePanel _side = SidePanel.Pages;

    [ObservableProperty]
    private bool _isTwoPages;

    /// <summary>Cuộn liền qua các trang; false là xem từng trang.</summary>
    [ObservableProperty]
    private bool _isContinuous = true;

    /// <summary>Tốc độ tự cuộn (điểm ảnh mỗi giây), 0 là không cuộn.</summary>
    [ObservableProperty]
    private double _autoScroll;

    [ObservableProperty]
    private bool _canGoBackView;

    /// <summary>Số trang mỗi lần sang trang.</summary>
    public int PageStep => IsTwoPages ? 2 : 1;

    /// <summary>Vị trí thanh kéo thu phóng, từ -2 (25%) tới 2 (400%): mỗi nấc là gấp đôi nên 100% nằm giữa.</summary>
    public double ZoomSlider
    {
        get => Math.Log2(Math.Clamp(Zoom, SmallestZoom, LargestZoom));
        set
        {
            // Thanh kéo tự gửi lại giá trị vừa nhận: bỏ qua, nếu không mức phóng ngoài khoảng này sẽ bị kéo về.
            if (Math.Abs(value - ZoomSlider) > 0.005)
            {
                Zoom = Math.Round(Math.Pow(2, value), 2);
            }
        }
    }

    partial void OnZoomChanged(double value) => OnPropertyChanged(nameof(ZoomSlider));

    partial void OnDocumentChanged(IPdfDocument? value)
    {
        _visited.Clear();
        CanGoBackView = false;
        AutoScroll = 0;
    }

    /// <summary>Mở khung bên trái; bấm lại khung đang mở thì đóng nó.</summary>
    [RelayCommand]
    private void ShowSide(SidePanel side) => Side = Side == side ? SidePanel.None : side;

    [RelayCommand]
    private void ToggleTwoPages() => IsTwoPages = !IsTwoPages;

    [RelayCommand]
    private void ToggleContinuous() => IsContinuous = !IsContinuous;

    /// <param name="to">"first", "previous", "next" hoặc "last".</param>
    [RelayCommand]
    private async Task TurnPageAsync(string to)
    {
        if (await CommitTextAsync())
        {
            TurnTo(to switch
            {
                "first" => 0,
                "previous" => CurrentPage - PageStep,
                "next" => CurrentPage + PageStep,
                _ => int.MaxValue,
            });
        }
    }

    /// <summary>Nhảy tới một trang và nhớ chỗ đang đứng để <see cref="GoBackViewAsync"/> quay lại.</summary>
    public async Task JumpToAsync(int page)
    {
        if (!await CommitTextAsync() || page == CurrentPage)
        {
            return;
        }

        _visited.Push(CurrentPage);
        CanGoBackView = true;
        TurnTo(page);
    }

    [RelayCommand]
    private async Task GoBackViewAsync()
    {
        if (await CommitTextAsync() && _visited.TryPop(out var page))
        {
            CanGoBackView = _visited.Count > 0;
            TurnTo(page);
        }
    }

    /// <summary>Số trang gõ ở thanh dưới. false là nhập sai (đã báo).</summary>
    public async Task<bool> GoToTypedAsync(string? text)
    {
        if (Document is not { } document)
        {
            return false;
        }

        if (!int.TryParse(text, out var page) || page < 1 || page > document.Pages.Count)
        {
            Toast.Warning("Số trang chưa đúng", $"Nhập số trang từ 1 đến {document.Pages.Count}.");
            return false;
        }

        await JumpToAsync(page - 1);
        return true;
    }

    /// <param name="speed">Điểm ảnh mỗi giây, 0 là dừng.</param>
    public async Task ScrollByItselfAsync(double speed)
    {
        if (speed > 0)
        {
            if (Document is null || !await CommitTextAsync())
            {
                return;
            }

            IsContinuous = true;
        }

        AutoScroll = speed;
    }

    [RelayCommand]
    private async Task StartSlideShowAsync()
    {
        if (!IsBusy && await CommitTextAsync() && Document is { } document)
        {
            AutoScroll = 0;
            SlideShow.Start(document, CurrentPage, TurnTo);
        }
    }

    [RelayCommand]
    private void ToggleFullScreen() => FullScreen.Toggle();

    [RelayCommand]
    private async Task GoHomeAsync()
    {
        if (await CommitTextAsync())
        {
            await AppNavigator.NavigateAsync(RouteNames.Home);
        }
    }

    [RelayCommand]
    private async Task OpenSettingsAsync()
    {
        if (await CommitTextAsync())
        {
            await AppNavigator.NavigateAsync(RouteNames.Settings);
        }
    }

    // ---- Ghi chú, file đính kèm ở khung bên trái ----

    /// <summary>Mọi ghi chú trong file. Dừng sớm khi <paramref name="stop"/> trả về true.</summary>
    public async Task<IReadOnlyList<(int Page, PdfNote Note)>> ReadAllNotesAsync(Func<bool> stop)
    {
        var all = new List<(int, PdfNote)>();
        for (var page = 0; page < (Document?.Pages.Count ?? 0) && !stop(); page++)
        {
            var at = page;
            all.AddRange((await ReadNotesAsync(page)).Select(n => (at, n)));
        }

        return all;
    }

    public Task DeleteNoteAsync(int page, PdfNote note) =>
        CanEdit && note.CanChange ? EditAsync(d => d.ChangeNoteAsync(page, note, null), "Không xoá được ghi chú") : Task.CompletedTask;

    public async Task SaveAttachmentAsync(PdfAttachment file)
    {
        if (IsBusy || !await EnsureCanCopyAsync() || await FolderDialog.ShowAsync() is not { } folder)
        {
            return;
        }

        await RunBusyAsync(async () =>
        {
            if (Document is not { } document || await document.ReadAttachmentAsync(file.Index) is not { } content)
            {
                Toast.Error("Không đọc được file đính kèm");
                return;
            }

            // Tên do người tạo file PDF đặt: bỏ phần thư mục và ký tự Windows không cho.
            var name = string.Concat(Path.GetFileName(file.Name.Replace('/', '\\')).Select(c => Path.GetInvalidFileNameChars().Contains(c) ? '_' : c)).Trim(' ', '.');
            var path = PdfExporter.FreePath(folder, name.Length == 0 ? "dinh-kem" : Path.GetFileNameWithoutExtension(name), Path.GetExtension(name));
            exporter.Report(await PdfExporter.WriteAsync(path, content), "Đã lưu file đính kèm", path);
        }, "Không lưu được file đính kèm");
    }

    // ---- Chụp vùng ----

    /// <summary>Chụp một vùng của trang thành ảnh, chép vào bộ nhớ tạm.</summary>
    public async Task CopyAreaAsync(int page, PdfRect area)
    {
        if (!await EnsureCanCopyAsync())
        {
            return;
        }

        await RunBusyAsync(async () =>
        {
            if (Document is not { } document)
            {
                return;
            }

            const double dpi = 200;
            var picture = await document.CaptureAsync(page, area, dpi);
            var png = await Task.Run(() => ImageFiles.FromBmpAsync(picture.ToPreviewBmp(), jpeg: false, dpi));
            Tool = EditorTool.Select;
            if (!await SystemClipboard.SetPictureAsync(png))
            {
                Toast.Error("Chưa chép được ảnh", "Bộ nhớ tạm đang bị chương trình khác giữ. Hãy thử lại.");
                return;
            }

            Toast.Show(ToastKind.Success, "Đã chụp vùng chọn", "Bấm Ctrl+V để dán vào Word, email…", 8000, "Lưu thành file", () => SaveAreaAsync(png).FireAndForget());
        }, "Không chụp được");
    }

    private async Task SaveAreaAsync(byte[] png)
    {
        if (await FolderDialog.ShowAsync() is { } folder)
        {
            var path = PdfExporter.FreePath(folder, Path.GetFileNameWithoutExtension(FileName) is { Length: > 0 } name ? name + "_vung-chup" : "vung-chup", ".png");
            exporter.Report(await PdfExporter.WriteAsync(path, png), "Đã lưu ảnh", path);
        }
    }
}
