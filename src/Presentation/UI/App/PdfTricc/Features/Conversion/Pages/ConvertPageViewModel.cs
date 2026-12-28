using System.ComponentModel;
using PdfTricc.Application.Common.Models;
using PdfTricc.Features.Conversion.Services;
using PdfTricc.Features.Editor.Services;
using PdfTricc.Features.Home.Services;
using PdfTricc.UI.Controls;
using PdfTricc.UI.Themes;

namespace PdfTricc.Features.Conversion.Pages;

public enum ConvertKind
{
    PdfToWord,
    PdfToExcel,
    PdfToImages,
    PdfToText,
    PdfToSearchable,
    PdfToEditable,
    WordToPdf,
    ExcelToPdf,
    PowerPointToPdf,
    PicturesToPdf,
}

/// <param name="Extension">Có dấu chấm.</param>
/// <param name="Merges">Mọi file đang chọn gộp thành một file ra.</param>
public sealed record ConvertFormat(string Name, string Extension, bool Merges = false);

/// <summary>Một công cụ ở thanh bên, có danh sách file và loại file ra riêng.</summary>
/// <param name="Inputs">Các loại file nhận vào.</param>
/// <param name="Office">Phần mềm dùng để chuyển sang PDF; null là không cần Office.</param>
public sealed record ConvertTool(ConvertKind Kind, string Title, string Icon, string[] Inputs, ConvertFormat[] Formats, OfficeApp? Office = null)
{
    /// <summary>Lấy nội dung từ PDF ra, nên có số trang và khoảng trang.</summary>
    public bool IsFromPdf => Office is null && Kind != ConvertKind.PicturesToPdf;

    public ObservableCollection<ConvertItem> Items { get; } = [];

    public ConvertFormat Format { get; set; } = Formats[0];
}

/// <summary>Màn chuyển đổi hàng loạt: thêm nhiều file rồi chuyển lần lượt, file nào lỗi thì ghi ở dòng của nó và làm tiếp file sau.</summary>
public sealed partial class ConvertPageViewModel : BaseViewModel
{
    public static readonly IReadOnlyList<int> Sharpness = [96, 150, 300];

    private readonly AppTabs _tabs;
    private readonly FileConverter _converter;
    private readonly RecentFiles _recent;
    private readonly LicenseDialog _license;
    private bool _picking;
    private CancellationTokenSource? _stop;
    private bool _isCheckingAll;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Items))]
    private ConvertTool _tool;

    /// <summary>null là cùng thư mục với file gốc.</summary>
    [ObservableProperty]
    private string? _outputFolder;

    [ObservableProperty]
    private int _dpi = 150;

    /// <summary>Nhận dạng chữ khi chuyển ảnh sang PDF; null là không.</summary>
    [ObservableProperty]
    private OcrLanguage? _ocr = OcrLanguage.Vietnamese;

    /// <summary>Đang chuyển tới file thứ mấy; rỗng là không chạy.</summary>
    [ObservableProperty]
    private string _progress = string.Empty;

    public ConvertPageViewModel(IAppNavigator appNavigator, AppTabs tabs, FileConverter converter, RecentFiles recent, LicenseDialog license)
        : base(appNavigator)
    {
        (_tabs, _converter, _recent, _license) = (tabs, converter, recent, license);
        string[] pdf = [".pdf"];
        List<ConvertTool> tools =
        [
            new(ConvertKind.PdfToWord, "PDF sang Word", AppIcons.Word, pdf, [new("Tài liệu Word (*.docx)", ".docx")]),
            new(ConvertKind.PdfToExcel, "PDF sang Excel", AppIcons.Excel, pdf, [new("Bảng tính Excel (*.xlsx)", ".xlsx")]),
            new(ConvertKind.PdfToImages, "PDF sang ảnh", AppIcons.Image, pdf, [new("Ảnh PNG (*.png)", ".png"), new("Ảnh JPG (*.jpg)", ".jpg")]),
            new(ConvertKind.PdfToText, "PDF sang TXT", AppIcons.Text, pdf, [new("File chữ (*.txt)", ".txt")]),
            new(ConvertKind.PdfToSearchable, "Làm PDF đọc được", AppIcons.Scan, pdf, [new("File PDF đọc được (*.pdf)", ".pdf")]),
            new(ConvertKind.PdfToEditable, "Scan sang chữ sửa được", AppIcons.Scan, pdf, [new("File PDF chữ sửa được (*.pdf)", ".pdf")]),
            new(ConvertKind.PicturesToPdf, "Ảnh sang PDF", AppIcons.Image, [".jpg", ".jpeg", ".png", ".tif", ".tiff", ".bmp"],
                [new("Gộp thành một file PDF", ".pdf", Merges: true), new("Mỗi ảnh một file PDF", ".pdf")]),
        ];
        AddOffice(ConvertKind.WordToPdf, "Word sang PDF", AppIcons.Word, OfficeApp.Word, ".docx", ".doc", ".docm", ".rtf");
        AddOffice(ConvertKind.ExcelToPdf, "Excel sang PDF", AppIcons.Excel, OfficeApp.Excel, ".xlsx", ".xls", ".xlsm", ".xlsb");
        AddOffice(ConvertKind.PowerPointToPdf, "PPT sang PDF", AppIcons.PowerPoint, OfficeApp.PowerPoint, ".pptx", ".ppt", ".pptm", ".ppsx");
        Tools = tools;
        _tool = tools[0];
        foreach (var tool in tools)
        {
            tool.Items.CollectionChanged += (_, _) => OnListChanged();
        }

        // Máy không có phần mềm Office đó thì không chuyển được, nên không bày ra.
        void AddOffice(ConvertKind kind, string title, string icon, OfficeApp app, params string[] inputs)
        {
            if (OfficeToPdf.IsInstalled(app))
            {
                tools.Add(new(kind, title, icon, inputs, [new("File PDF (*.pdf)", ".pdf")], app));
            }
        }
    }

    public IReadOnlyList<ConvertTool> Tools { get; }

    public ObservableCollection<ConvertItem> Items => Tool.Items;

    public bool CanConvert => Items.Any(i => i.IsChecked);

    public bool AllChecked
    {
        get => Items.Count > 0 && Items.All(i => i.IsChecked);
        set
        {
            _isCheckingAll = true;
            foreach (var item in Items)
            {
                item.IsChecked = value;
            }

            _isCheckingAll = false;
            OnListChanged();
        }
    }

    /// <summary>Thêm, bớt, đánh dấu file, hoặc đổi công cụ.</summary>
    public event EventHandler? ListChanged;

    partial void OnToolChanged(ConvertTool value) => OnListChanged();

    private void OnListChanged()
    {
        if (!_isCheckingAll)
        {
            ListChanged?.Invoke(this, EventArgs.Empty);
        }
    }

    /// <summary>Mở màn này với công cụ đã chọn sẵn.</summary>
    public Task ShowAsync(ConvertKind kind)
    {
        Tool = Tools.FirstOrDefault(t => t.Kind == kind) ?? Tool;
        return _tabs.OpenPageAsync(RouteNames.Convert);
    }

    // ---- Danh sách ----

    public async Task PickFilesAsync()
    {
        if (await PickOnceAsync<IReadOnlyList<string>>(async () => await PdfOpener.PickManyAsync(PdfOpener.Options(Tool.Title, Tool.Inputs))) is { Count: > 0 } paths)
        {
            await AddAsync(paths);
        }
    }

    public async Task PickFolderAsync()
    {
        if (await PickOnceAsync(() => FolderDialog.ShowAsync()) is { } folder)
        {
            await AddAsync([folder]);
        }
    }

    /// <summary>Thêm file và các file nằm ngay trong những thư mục được đưa vào.</summary>
    public async Task AddAsync(IReadOnlyList<string> paths)
    {
        var tool = Tool;
        var (found, others, unreadable) = await Task.Run(() => Find(paths, tool.Inputs));
        var had = tool.Items.Select(i => i.Path).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var added = found.Where(had.Add).Select(p => new ConvertItem(p)).ToList();
        foreach (var item in added)
        {
            item.PropertyChanged += OnItemChanged;
            if (!tool.IsFromPdf)
            {
                item.Set(ConvertState.Ready, "Sẵn sàng");
            }

            tool.Items.Add(item);
        }

        var kinds = string.Join(", ", tool.Inputs);
        if (unreadable.Count > 0)
        {
            Toast.Warning("Không đọc được thư mục", string.Join(", ", unreadable));
        }
        else if (found.Count == 0)
        {
            Toast.Warning("Không có file phù hợp", $"“{tool.Title}” chỉ nhận {kinds}. Thư mục con không được tìm.");
        }
        else if (others > 0)
        {
            Toast.Info($"Đã bỏ qua {others} file khác loại", $"“{tool.Title}” chỉ nhận {kinds}.");
        }
        else if (added.Count == 0)
        {
            Toast.Info("File đã có trong danh sách");
        }

        if (tool.IsFromPdf)
        {
            foreach (var item in added.Where(tool.Items.Contains))
            {
                await ReadAsync(item);
            }
        }
    }

    // Số file khác loại chỉ tính các file được chọn thẳng: thư mục lẫn nhiều loại là chuyện thường.
    private static (List<string> Found, int Others, List<string> Unreadable) Find(IReadOnlyList<string> paths, string[] extensions)
    {
        var (found, others, unreadable) = (new List<string>(), 0, new List<string>());
        foreach (var path in paths)
        {
            if (Directory.Exists(path))
            {
                try
                {
                    found.AddRange(Directory.EnumerateFiles(path).Where(Fits).OrderBy(p => p, StringComparer.CurrentCultureIgnoreCase));
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    Log.Warning(ex, "Không đọc được thư mục");
                    unreadable.Add(Path.GetFileName(path));
                }
            }
            else if (Fits(path))
            {
                found.Add(path);
            }
            else
            {
                others++;
            }
        }

        return (found, others, unreadable);

        // "~$" là file khoá Office tự tạo khi đang mở tài liệu.
        bool Fits(string path) => extensions.Contains(Path.GetExtension(path), StringComparer.OrdinalIgnoreCase) && !Path.GetFileName(path).StartsWith("~$", StringComparison.Ordinal);
    }

    private async Task ReadAsync(ConvertItem item)
    {
        var (state, text) = (ConvertState.Ready, "Sẵn sàng");
        try
        {
            await using var document = await _converter.OpenAsync(item.Path, item.Password);
            item.ShowPages(document.Pages.Count);
        }
        catch (Exception ex)
        {
            (state, text) = Explain(ex);
        }

        if (item.State == ConvertState.Reading) // có thể đã được đưa vào chuyển trong lúc đang đếm trang
        {
            item.Set(state, text);
        }
    }

    public async Task UnlockAsync(ConvertItem item)
    {
        string? error = null;
        while (await AppNavigator.PromptPasswordAsync("File được bảo vệ", $"Nhập mật khẩu của “{item.Name}”. Nếu file cấm sao chép thì cần mật khẩu chủ sở hữu.", error) is { } password)
        {
            try
            {
                await using var document = await _converter.OpenAsync(item.Path, password);
                item.Password = password;
                item.ShowPages(document.Pages.Count);
                item.Set(ConvertState.Ready, "Sẵn sàng");
                return;
            }
            catch (ConvertException ex) when (ex.IsLocked)
            {
                error = "Mật khẩu chưa đúng, hoặc không phải mật khẩu chủ sở hữu.";
            }
            catch (ConvertException ex)
            {
                item.Set(ConvertState.Failed, ex.Message);
                return;
            }
        }
    }

    public void Remove(ConvertItem item)
    {
        if (item.IsIdle)
        {
            item.PropertyChanged -= OnItemChanged;
            Tools.First(t => t.Items.Contains(item)).Items.Remove(item);
        }
    }

    /// <summary>Bỏ mọi file khỏi danh sách, trừ file đang chờ hoặc đang chuyển. File trên đĩa vẫn còn.</summary>
    public void Clear()
    {
        foreach (var item in Items.Where(i => i.IsIdle).ToList())
        {
            Remove(item);
        }
    }

    private void OnItemChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(ConvertItem.IsChecked))
        {
            OnListChanged();
        }
    }

    // ---- Chuyển ----

    public async Task ConvertAsync()
    {
        if (IsBusy || !await _license.AllowAsync())
        {
            return;
        }

        var tool = Tool;
        var items = tool.Items.Where(i => i.IsChecked).ToList();
        if (items.Count == 0)
        {
            return;
        }

        var ocr = tool.Kind is ConvertKind.PicturesToPdf or ConvertKind.PdfToWord ? Ocr
            : tool.Kind is ConvertKind.PdfToSearchable or ConvertKind.PdfToEditable ? Ocr ?? OcrLanguage.Vietnamese
            : null;
        var options = new ConvertOptions(tool.Office, tool.Format.Extension, Dpi, OutputFolder, ocr, Flatten: tool.Kind == ConvertKind.PdfToEditable);
        await RunBusyAsync(() => tool.Format.Merges ? MergeAsync(items, options) : RunAsync(items, options, tool), "Không chuyển được file");
    }

    /// <summary>Dừng ở chỗ gần nhất dừng được. File đang nhờ Office chuyển thì chờ nốt file đó.</summary>
    public void Stop()
    {
        if (_stop is { IsCancellationRequested: false } stop)
        {
            stop.Cancel();
            Progress = "Đang dừng…";
        }
    }

    /// <summary>Hỏi trước khi đóng cửa sổ giữa lúc đang chuyển. true là đóng được.</summary>
    public async Task<bool> ConfirmStopAsync()
    {
        if (!await AppNavigator.ConfirmAsync("Đang chuyển đổi file", "Đóng bây giờ thì các file chưa chuyển sẽ bị bỏ dở. File đã chuyển xong vẫn còn.", "Dừng và đóng", "Chuyển tiếp"))
        {
            return false;
        }

        Stop();
        for (var i = 0; i < 300 && IsBusy; i++)
        {
            await Task.Delay(100); // tắt ngang thì Office ẩn còn chạy ngầm; chờ nhiều nhất 30 giây
        }

        return true;
    }

    /// <summary>Gộp mọi ảnh thành một file. Một ảnh hỏng thì không tạo file, để khỏi thiếu trang mà không biết.</summary>
    private async Task MergeAsync(List<ConvertItem> items, ConvertOptions options)
    {
        using var stop = _stop = new CancellationTokenSource();
        var at = 0;
        try
        {
            items.ForEach(i => i.Set(ConvertState.Waiting, "Đang chờ"));
            var path = await _converter.PicturesToPdfAsync([.. items.Select(i => i.Path)], options, i =>
            {
                at = i;
                Progress = $"Đang đọc ảnh {i + 1}/{items.Count}";
                items[i].Set(ConvertState.Running, "Đang đọc ảnh…");
            }, text =>
            {
                at = -1;
                if (_stop is { IsCancellationRequested: false })
                {
                    Progress = text;
                }
            }, stop.Token);
            items.ForEach(i => i.Finish(path));
            _recent.Add(path);
            Toast.Show(ToastKind.Success, $"Đã gộp {items.Count} ảnh thành một file PDF", Path.GetFileName(path), 8000, "Mở file", () => _tabs.OpenFilesAsync([path]).FireAndForget());
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception ex)
        {
            var (state, text) = Explain(ex);
            (at >= 0 ? items[at] : items[0]).Set(state, text);
            Toast.Warning("Chưa tạo được file PDF", at >= 0 ? $"Ảnh “{items[at].Name}”: {text}. Bỏ ảnh này rồi chuyển lại." : text);
        }
        finally
        {
            foreach (var item in items.Where(i => !i.IsIdle))
            {
                item.Set(ConvertState.Ready, "Sẵn sàng");
            }

            _stop = null;
            Progress = string.Empty;
        }
    }

    private async Task RunAsync(List<ConvertItem> items, ConvertOptions options, ConvertTool tool)
    {
        using var stop = _stop = new CancellationTokenSource();
        var (done, failed) = (0, 0);
        try
        {
            items.ForEach(i => i.Set(ConvertState.Waiting, "Đang chờ"));
            for (var i = 0; i < items.Count && !stop.IsCancellationRequested; i++)
            {
                var item = items[i];
                Progress = $"Đang chuyển file {i + 1}/{items.Count}";
                item.Set(ConvertState.Running, "Đang mở file…");
                try
                {
                    void Tell(string text) => item.StatusText = item.State == ConvertState.Running ? text : item.StatusText;
                    item.Finish(tool.Kind == ConvertKind.PicturesToPdf
                        ? await _converter.PicturesToPdfAsync([item.Path], options, _ => Tell("Đang đọc ảnh…"), Tell, stop.Token)
                        : await _converter.ConvertAsync(item.Path, item.Password, item.From, item.To, options, Tell, stop.Token));
                    done++;
                    if (!tool.IsFromPdf || tool.Kind is ConvertKind.PdfToSearchable or ConvertKind.PdfToEditable)
                    {
                        _recent.Add(item.Output!); // là PDF nên mở lại được từ trang chủ
                    }
                }
                catch (OperationCanceledException)
                {
                    item.Set(ConvertState.Ready, "Đã dừng");
                }
                catch (Exception ex)
                {
                    var (state, text) = Explain(ex);
                    item.Set(state, text);
                    failed++;
                }
            }
        }
        finally
        {
            foreach (var item in items.Where(i => !i.IsIdle))
            {
                item.Set(ConvertState.Ready, "Đã dừng");
            }

            _stop = null;
            Progress = string.Empty;
        }

        if (failed > 0)
        {
            Toast.Warning($"Đã chuyển {done} file, {failed} file lỗi", "Lý do ghi ở cột Trạng thái của từng file.");
        }
        else if (done > 0)
        {
            Toast.Success($"Đã chuyển xong {done} file");
        }
    }

    private static (ConvertState State, string Text) Explain(Exception ex)
    {
        if (ex is ConvertException known)
        {
            return (known.IsLocked ? ConvertState.Locked : ConvertState.Failed, known.Message);
        }

        Log.Error(ex, "Chuyển đổi file thất bại");
        return (ConvertState.Failed, ex switch
        {
            FileNotFoundException or DirectoryNotFoundException => "File không còn ở chỗ cũ",
            UnauthorizedAccessException => "Không có quyền mở file",
            IOException => "Không đọc được, file có thể đang mở ở chương trình khác",
            _ => "Không chuyển được file này",
        });
    }

    // ---- Kết quả ----

    public async Task OpenOutputAsync(ConvertItem item)
    {
        if (item.Output is not { } path || !Path.Exists(path))
        {
            Toast.Warning("Không tìm thấy kết quả", "File đã bị xoá, đổi tên hoặc chuyển chỗ.");
        }
        else if (Path.GetExtension(path).Equals(".pdf", StringComparison.OrdinalIgnoreCase) && File.Exists(path))
        {
            await _tabs.OpenFilesAsync([path]);
        }
        else
        {
            try
            {
                System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(path) { UseShellExecute = true })?.Dispose();
            }
            catch (Win32Exception ex)
            {
                Log.Warning(ex, "Không mở được file kết quả");
                Toast.Warning("Không mở được file", "Máy chưa có phần mềm mở loại file này. File vẫn nằm trong thư mục xuất.");
            }
        }
    }

    public void ShowOutput(ConvertItem item)
    {
        if (item.Output is { } path && Path.Exists(path))
        {
            PdfExporter.ShowInFolder(path);
        }
        else
        {
            Toast.Warning("Không tìm thấy kết quả", "File đã bị xoá, đổi tên hoặc chuyển chỗ.");
        }
    }

    // ---- Công cụ nằm trong màn chỉnh sửa: mở file rồi bật luôn ----

    public async Task EditAsync(OrganizeMode mode)
    {
        if (await _license.AllowAsync() && await PickOnceAsync(() => PdfOpener.PickAsync()) is { } path && await _tabs.OpenFilesAsync([path])
            && _tabs.Active?.Editor is { } editor && editor.Organize != mode)
        {
            editor.StartOrganizeCommand.Execute(mode);
        }
    }

    /// <summary>Hộp chọn file không khoá cửa sổ chính, nên bấm tiếp lúc nó đang mở thì bỏ qua.</summary>
    private async Task<T?> PickOnceAsync<T>(Func<Task<T?>> pick) where T : class
    {
        if (_picking)
        {
            return null;
        }

        _picking = true;
        try
        {
            return await pick();
        }
        catch (System.Runtime.InteropServices.COMException ex)
        {
            // Hộp chọn của Windows không trả được file nằm trong thư mục ẩn, ví dụ AppData.
            Log.Warning(ex, "Hộp chọn không trả được file");
            Toast.Warning("Không lấy được file đã chọn", "Có thể file nằm trong thư mục ẩn. Hãy chép sang thư mục khác rồi thêm lại.");
            return null;
        }
        finally
        {
            _picking = false;
        }
    }
}
