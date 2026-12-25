using System.Globalization;
using PdfTricc.Application.Common.Interfaces;
using PdfTricc.Application.Common.Models;
using PdfTricc.Features.Editor.Services;
using PdfTricc.Features.Home.Services;
using PdfTricc.Features.Home.Views;
using PdfTricc.UI.Controls;

namespace PdfTricc.Features.Home.Pages;

/// <param name="Size">null là file không còn ở chỗ cũ.</param>
public sealed record RecentRow(RecentFile File, long? Size)
{
    private static readonly CultureInfo Vietnamese = CultureInfo.GetCultureInfo("vi-VN");

    public string Path => File.Path;

    public string Name => System.IO.Path.GetFileName(File.Path);

    public string OpenedText => File.Opened.ToString("dd/MM/yyyy HH:mm", Vietnamese);

    public string SizeText => Size switch
    {
        null => "Không tìm thấy",
        < 1_048_576 => (Size.Value / 1024.0).ToString("0.## 'KB'", Vietnamese),
        _ => (Size.Value / 1_048_576.0).ToString("0.## 'MB'", Vietnamese),
    };
}

/// <summary>Trang chủ: các công cụ làm một lần rồi xong (chuyển đổi, ghép, tách), file gần đây, và lối vào màn chỉnh sửa.</summary>
public sealed partial class HomePageViewModel(
    IAppNavigator appNavigator, EditorPageViewModel editor, IPdfEngine engine, PdfOpener opener, PdfExporter exporter, RecentFiles recent, IAppInfoService appInfo)
    : BaseViewModel(appNavigator)
{
    private IReadOnlyList<RecentRow> _all = [];

    /// <summary>Đang làm gì, hiện đè lên trang; rỗng là không làm gì hoặc đang chờ người dùng chọn.</summary>
    [ObservableProperty]
    private string _busyText = string.Empty;

    /// <summary>File gần đây, đã lọc theo ô tìm.</summary>
    [ObservableProperty]
    private IReadOnlyList<RecentRow> _files = [];

    [ObservableProperty]
    private string _search = string.Empty;

    public bool HasRecent => recent.Items.Count > 0;

    partial void OnSearchChanged(string value) => Filter();

    public override async Task OnAppearingAsync()
    {
        await base.OnAppearingAsync();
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
            Filter();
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
    private void Filter() => Files = string.IsNullOrWhiteSpace(Search)
        ? _all
        : [.. _all.Where(r => CultureInfo.InvariantCulture.CompareInfo.IndexOf(r.Name, Search.Trim(), CompareOptions.IgnoreCase | CompareOptions.IgnoreNonSpace) >= 0)];

    // ---- Mở ----

    [RelayCommand]
    private Task OpenAsync() => IsBusy ? Task.CompletedTask : editor.PickAndOpenAsync();

    [RelayCommand]
    private Task NewFileAsync() => IsBusy ? Task.CompletedTask : editor.NewFileAsync();

    public Task OpenFileAsync(string path) => IsBusy ? Task.CompletedTask : editor.OpenFileAsync(path);

    [RelayCommand]
    private async Task OpenRecentAsync(RecentRow row)
    {
        if (row.Size is null && !File.Exists(row.Path))
        {
            Toast.Show(ToastKind.Warning, "Không tìm thấy file", $"“{row.Name}” đã bị xoá, đổi tên hoặc chuyển chỗ.", 8000, "Bỏ khỏi danh sách", () => recent.Remove([row.Path]));
            return;
        }

        await OpenFileAsync(row.Path);
    }

    public void RemoveRecent(IReadOnlyCollection<string> paths) => recent.Remove(paths);

    [RelayCommand]
    private Task EditPdfAsync() => AppNavigator.NavigateAsync(RouteNames.Editor);

    [RelayCommand]
    private Task OpenSettingsAsync() => AppNavigator.NavigateAsync(RouteNames.Settings);

    [RelayCommand]
    private Task AboutAsync() => AppNavigator.ShowAlertAsync(AppConstants.AppName, $"Tác giả: {AppConstants.Author}\nPhần mềm chỉnh sửa PDF, phiên bản {appInfo.Version}", "Đóng");

    // ---- Lấy nội dung ra khỏi PDF ----

    /// <summary>"docx", "xlsx" hoặc "txt".</summary>
    [RelayCommand]
    private Task PdfToTextAsync(string format) => WithPdfAsync(d => exporter.ExportTextAsync(d, Path.GetFileName(d.Path), format, Working), "Không chuyển được file");

    [RelayCommand]
    private Task PdfToImagesAsync() => WithPdfAsync(d => exporter.ExportImagesAsync(d, Path.GetFileName(d.Path), Working), "Không xuất được ảnh");

    [RelayCommand]
    private Task SplitAsync() => WithPdfAsync(d => exporter.SplitAsync(d, Path.GetFileName(d.Path), Working), "Không tách được file");

    private Task WithPdfAsync(Func<IPdfDocument, Task> work, string errorMessage) => WorkAsync(async () =>
    {
        if (await PdfOpener.PickAsync() is not { } path || await opener.OpenForCopyAsync(path) is not { } document)
        {
            return;
        }

        await using (document)
        {
            await work(document);
        }
    }, errorMessage);

    private void Working(string text) => BusyText = text;

    private async Task WorkAsync(Func<Task> work, string errorMessage)
    {
        await RunBusyAsync(async () =>
        {
            try
            {
                await work();
            }
            finally
            {
                BusyText = string.Empty;
            }
        }, errorMessage);
    }

    // ---- Ghép ----

    [RelayCommand]
    private Task MergeAsync() => WorkAsync(async () =>
    {
        var picked = await PdfOpener.PickManyAsync();
        if (picked.Count == 0 || await MergeFilesDialog.ShowAsync(picked) is not { } paths)
        {
            return;
        }

        await using var merged = await engine.CreateAsync(paths[0]);
        foreach (var path in paths)
        {
            BusyText = string.Empty; // file có mật khẩu thì hộp hỏi phải bấm được
            if (await opener.OpenForCopyAsync(path) is not { } source)
            {
                return;
            }

            await using (source)
            {
                BusyText = $"Đang ghép “{Path.GetFileName(path)}”…";
                await merged.InsertPagesAsync(source, [.. Enumerable.Range(0, source.Pages.Count)], merged.Pages.Count);
            }
        }

        await merged.DeletePagesAsync([0]); // trang trắng của file mới tạo
        BusyText = string.Empty;
        var folder = Path.GetDirectoryName(paths[0])!;
        var suggested = PdfExporter.FreePath(folder, Path.GetFileNameWithoutExtension(paths[0]) + "_da-ghep", ".pdf");
        if (await SavePdfDialog.ShowAsync(folder, Path.GetFileName(suggested)) is not { } target)
        {
            return;
        }

        BusyText = "Đang lưu file đã ghép…";
        Finish(await merged.SaveAsync(target), $"Đã ghép {paths.Count} file, {merged.Pages.Count} trang", target);
    }, "Không ghép được file");

    // ---- Office sang PDF ----

    [RelayCommand]
    private Task OfficeToPdfAsync(OfficeApp app) => WorkAsync(async () =>
    {
        string[] extensions = app switch
        {
            OfficeApp.Word => [".docx", ".doc", ".docm", ".rtf"],
            OfficeApp.Excel => [".xlsx", ".xls", ".xlsm", ".xlsb"],
            _ => [".pptx", ".ppt", ".pptm", ".ppsx"],
        };
        if (await PdfOpener.PickAsync(PdfOpener.Options($"Chọn file {app}", extensions)) is not { } source
            || await SavePdfDialog.ShowAsync(Path.GetDirectoryName(source)!, Path.GetFileNameWithoutExtension(source) + ".pdf") is not { } target)
        {
            return;
        }

        // Ghi ra chỗ tạm trước: chuyển hỏng giữa chừng thì file cũ ở nơi lưu vẫn còn.
        var temp = Path.Combine(Path.GetTempPath(), $"pdftricc-{Guid.NewGuid():N}.pdf");
        try
        {
            BusyText = $"Đang nhờ Microsoft {app} chuyển ra PDF…";
            await OfficeToPdf.ConvertAsync(app, source, temp);
            Finish(await PdfExporter.WriteAsync(target, await File.ReadAllBytesAsync(temp)), "Đã chuyển ra PDF", target);
        }
        catch (OfficeException ex)
        {
            Log.Warning(ex, "Không chuyển được {App} ra PDF", app);
            Toast.Error("Không chuyển được file", ex.Message);
        }
        finally
        {
            TryDelete(temp);
        }
    }, "Không chuyển được file");

    private void Finish(PdfSaveStatus status, string done, string path)
    {
        exporter.Report(status, done, path);
        if (status == PdfSaveStatus.Success)
        {
            recent.Add(path); // bấm vào danh sách là mở ra xem được
        }
    }

    private static void TryDelete(string path)
    {
        try
        {
            File.Delete(path);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Log.Warning(ex, "Không xoá được file tạm");
        }
    }

    // ---- Công cụ nằm trong màn chỉnh sửa: mở file rồi bật luôn ----

    [RelayCommand]
    private Task SignAsync() => EditWithAsync(() => editor.ChooseToolCommand.Execute(EditorTool.Signature));

    [RelayCommand]
    private Task PageNumbersAsync() => EditWithAsync(() => editor.PageNumbersCommand.Execute(null));

    [RelayCommand]
    private Task WatermarkAsync() => EditWithAsync(() => editor.WatermarkCommand.Execute(null));

    [RelayCommand]
    private Task ReplaceTextAsync() => EditWithAsync(() => editor.OpenFindCommand.Execute("replace"));

    [RelayCommand]
    private Task PrintAsync() => EditWithAsync(() => editor.PrintCommand.Execute(null));

    private async Task EditWithAsync(Action start)
    {
        if (!IsBusy && await editor.PickAndOpenAsync())
        {
            start();
        }
    }
}
