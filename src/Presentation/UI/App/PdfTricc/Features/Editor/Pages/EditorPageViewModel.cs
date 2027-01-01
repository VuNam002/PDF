using PdfTricc.Application.Common.Ai;
using PdfTricc.Application.Common.Interfaces;
using PdfTricc.Application.Common.Models;
using PdfTricc.Features.Editor.Services;
using PdfTricc.Features.Editor.Views;
using PdfTricc.Features.Home.Services;
using PdfTricc.Infrastructure.Stamps;

namespace PdfTricc.Features.Editor.Pages;

public sealed partial class EditorPageViewModel(
    IAppNavigator appNavigator, IPdfEngine engine, IOcrEngine ocr, RecoveryStore recovery, PdfOpener opener, PdfExporter exporter, RecentFiles recent, StampLibrary stamps, AppTabs tabs, SettingsDialog settings, ILicenseService license, LicenseDialog licenseDialog, IChatModelFactory chatModels, IMcpHost mcpHost, IServiceProvider services) : BaseViewModel(appNavigator)
{
    private static readonly double[] ZoomSteps = [0.25, 0.5, 0.75, 1, 1.25, 1.5, 2, 3, 4];

    private string? _savedPath; 
    private bool _overwriteAgreed; 
    private bool _isSaving;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasDocument))]
    [NotifyPropertyChangedFor(nameof(HasNoDocument))]
    [NotifyPropertyChangedFor(nameof(PageText))]
    [NotifyPropertyChangedFor(nameof(PageCountText))]
    [NotifyPropertyChangedFor(nameof(FileName))]
    [NotifyPropertyChangedFor(nameof(FolderText))]
    [NotifyPropertyChangedFor(nameof(CanSelect))]
    private IPdfDocument? _document;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(PageText))]
    private int _currentPage;

    /// <summary>Các trang đang chọn ở cột trái (chỉ số từ 0, tăng dần). Thao tác trang áp dụng cho các trang này.</summary>
    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(RotateLeftCommand), nameof(RotateRightCommand), nameof(DeletePagesCommand), nameof(DuplicatePagesCommand), nameof(ExtractPagesCommand))]
    private IReadOnlyList<int> _selectedPages = [0];

    /// <summary>Ở màn xếp trang, bấm ra ngoài thì không còn trang nào được chọn.</summary>
    private bool HasSelectedPages => SelectedPages.Count > 0;

    partial void OnCurrentPageChanged(int value)
    {
        if (SelectedPages.Count <= 1)
        {
            SelectedPages = [value];
        }
    }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ZoomText))]
    private double _zoom = 1;

    /// <summary>Được sửa: file không cấm sửa, và nếu đã ký số thì người dùng đã đồng ý (BR02, BR03).</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsViewOnly))]
    [NotifyPropertyChangedFor(nameof(ViewOnlyText))]
    [NotifyPropertyChangedFor(nameof(ViewOnlyAction))]
    [NotifyPropertyChangedFor(nameof(CanUndo))]
    [NotifyPropertyChangedFor(nameof(CanRedo))]
    [NotifyPropertyChangedFor(nameof(CanSelect))]
    [NotifyPropertyChangedFor(nameof(CanCut))]
    [NotifyPropertyChangedFor(nameof(CanPasteMany))]
    private bool _canEdit;

    /// <summary>Tăng sau mỗi lần nội dung đổi để vùng xem vẽ lại.</summary>
    [ObservableProperty]
    private int _contentVersion;

    public bool CanUndo => Document is { CanUndo: true } && CanEdit;

    public bool CanRedo => Document is { CanRedo: true } && CanEdit;

    public bool HasUnsavedChanges => Document is { HasUnsavedChanges: true };

    public bool HasDocument => Document is not null;

    public bool HasNoDocument => Document is null;

    /// <summary>Nơi file được lưu gần nhất, chưa lưu lần nào thì là file gốc.</summary>
    public string? CurrentPath => _savedPath ?? Document?.Path;

    public string FileName => Path.GetFileName(CurrentPath) ?? string.Empty;

    /// <summary>Thư mục của file, viết tiếp sau <see cref="FileName"/> ở mép trên cửa sổ.</summary>
    public string FolderText => Document is not { } document ? string.Empty
        : File.Exists(_savedPath ?? document.Path) ? $"  –  {Path.GetDirectoryName(_savedPath ?? document.Path)}" : "  –  Chưa lưu";

    public string PageText => Document is null ? string.Empty : $"Trang {CurrentPage + 1} / {Document.Pages.Count}";

    public string PageCountText => Document is null ? string.Empty : $"/ {Document.Pages.Count}";

    public string ZoomText => $"{Zoom * 100:0}%";

    public bool IsViewOnly => HasDocument && !CanEdit;

    public string ViewOnlyText => !license.CanUse ? $"{licenseDialog.Summary}. Chỉ còn xem và in."
        : Document is { CanEdit: false }
        ? "File này không cho chỉnh sửa. Nhập mật khẩu chủ sở hữu để sửa."
        : "File này đã được ký số, đang ở chế độ chỉ xem.";

    public string ViewOnlyAction => !license.CanUse ? "Kích hoạt" : Document is { CanEdit: false } ? "Nhập mật khẩu" : "Cho phép sửa";

    [RelayCommand]
    private Task OpenAsync() => IsBusy ? Task.CompletedTask : tabs.PickAndOpenAsync();

    public Task OpenDroppedAsync(IReadOnlyList<string> paths) => tabs.OpenFilesAsync(paths);

    /// <summary>File mới có một trang trắng; chỉ thành file trên đĩa khi người dùng lưu.</summary>
    public Task NewFileAsync() => RunBusyAsync(async () =>
    {
        var folder = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);
        var path = PdfExporter.FreePath(folder, "Tài liệu mới", ".pdf");
        for (var i = 2; tabs.Find(path) is not null; i++) 
        {
            path = PdfExporter.FreePath(folder, $"Tài liệu mới {i}", ".pdf");
        }

        await ShowAsync(await engine.CreateAsync(path), page: 0);
    }, "Không tạo được file mới");

    /// <summary>Chỉ gọi khi vừa tạo; muốn mở thêm file thì qua <see cref="AppTabs"/>.</summary>
    public Task OpenFileAsync(string path) => RunBusyAsync(() => OpenCoreAsync(path), "Không mở được file");

    private async Task OpenCoreAsync(string path)
    {
        if (await opener.OpenAsync(path) is { } document)
        {
            await ShowAsync(document, page: 0);
            if (ReferenceEquals(Document, document))
            {
                recent.Add(document.Path);
            }
        }
    }

    private async Task ShowAsync(IPdfDocument document, int page)
    {
        if (!await ConfirmDiscardAsync())
        {
            await document.DisposeAsync();
            return;
        }

        tabs.Show(this);
        await recovery.ClearAsync();
        var old = Document;
        _savedPath = null;
        _overwriteAgreed = false;
        CloseFind();
        _texts.Clear();
        Editing = null;
        Tool = EditorTool.Select;
        SelectedPages = [page];
        CurrentPage = page;
        CanEdit = license.CanUse && document is { CanEdit: true, IsSigned: false };
        Document = document;
        ForgetDocumentItems();
        NotifyViewOnly();
        NotifyEdited();
        if (old is not null)
        {
            await old.DisposeAsync();
        }

        if (license.CanUse && document is { CanEdit: true, IsSigned: true })
        {
            await ConfirmSignedAsync();
        }
    }

    private async Task ConfirmSignedAsync() => CanEdit = await AppNavigator.ConfirmAsync(
        "Sửa file đã ký số?", "Nếu bạn sửa, chữ ký số sẽ mất hiệu lực.", "Vẫn sửa", "Chỉ xem", kind: MessageKind.Signature);

    /// <summary>Nút trên dải "chỉ xem": nhập mật khẩu chủ sở hữu, hoặc đồng ý sửa file đã ký.</summary>
    [RelayCommand]
    private Task UnlockAsync() => RunBusyAsync(async () =>
    {
        if (!license.CanUse)
        {
            await licenseDialog.ShowAsync();
            return;
        }

        if (Document is not { } current)
        {
            return;
        }

        if (current.CanEdit)
        {
            await ConfirmSignedAsync();
            return;
        }

        await UnlockWithOwnerPasswordAsync(current, "Mở khoá chỉnh sửa", "File này không cho chỉnh sửa. Nhập mật khẩu chủ sở hữu để sửa.", d => d.CanEdit);
    }, "Không mở khoá được file");

    /// <summary>File cấm sao chép thì hỏi mật khẩu chủ sở hữu (BR02). true là file đang mở cho sao chép.</summary>
    private Task<bool> EnsureCanCopyAsync() => EnsureAsync("File cấm sao chép", "File này không cho sao chép nội dung. Nhập mật khẩu chủ sở hữu để sao chép.", d => d.CanCopy);

    private async Task<bool> EnsureAsync(string title, string message, Func<IPdfDocument, bool> allowed)
    {
        if (Document is { } current && !allowed(current))
        {
            await RunBusyAsync(() => UnlockWithOwnerPasswordAsync(current, title, message, allowed), "Không mở khoá được file");
            return false; // file vừa được mở lại: người dùng chọn lại rồi làm tiếp
        }

        return Document is not null;
    }

    private async Task UnlockWithOwnerPasswordAsync(IPdfDocument current, string title, string message, Func<IPdfDocument, bool> allowed)
    {
        string? error = null;
        while (await AppNavigator.PromptPasswordAsync(title, message, error) is { } password)
        {
            var result = await engine.OpenAsync(current.Path, password);
            if (result is { Status: PdfOpenStatus.Success, Document: { } unlocked } && allowed(unlocked))
            {
                await ShowAsync(unlocked, CurrentPage);
                return;
            }

            if (result.Document is { } limited)
            {
                await limited.DisposeAsync(); 
            }

            if (result.Status is PdfOpenStatus.Unreadable or PdfOpenStatus.Corrupted)
            {
                Toast.Error("Không đọc được file", "File đã bị xoá, di chuyển hoặc thay đổi. Hãy mở lại.");
                return;
            }

            error = "Mật khẩu chủ sở hữu không đúng. Hãy nhập lại.";
        }
    }

    /// <summary>Vừa kích hoạt: mở khoá luôn file đang xem.</summary>
    public void OnLicenseChanged()
    {
        if (license.CanUse && Document is { CanEdit: true, IsSigned: false })
        {
            CanEdit = true;
        }

        NotifyViewOnly();
    }

    // Hết hạn giữa chừng thì phần đã sửa vẫn lưu được, không để ai mất công việc đang làm.
    private async Task<bool> CanSaveAsync() => HasUnsavedChanges || await licenseDialog.AllowAsync();

    private void NotifyViewOnly()
    {
        OnPropertyChanged(nameof(IsViewOnly));
        OnPropertyChanged(nameof(ViewOnlyText));
        OnPropertyChanged(nameof(ViewOnlyAction));
    }

    [RelayCommand]
    private async Task UndoAsync()
    {
        if (await CommitTextAsync() && CanUndo)
        {
            _placed = null;
            await EditAsync(d => d.UndoAsync(), "Không hoàn tác được");
        }
    }

    [RelayCommand]
    private async Task RedoAsync()
    {
        if (await CommitTextAsync() && CanRedo)
        {
            await EditAsync(d => d.RedoAsync(), "Không làm lại được");
        }
    }

    /// <summary>Chạy một thao tác làm đổi nội dung rồi vẽ lại. Các chức năng sửa ở bước sau cũng đi qua đây.</summary>
    /// <param name="select">Các trang được chọn sau khi sửa; null là chỉ chọn trang đang xem.</param>
    private async Task EditAsync(Func<IPdfDocument, Task> edit, string errorMessage, IReadOnlyList<int>? select = null)
    {
        if (await CommitTextAsync())
        {
            await RunBusyAsync(() => EditCoreAsync(edit, select), errorMessage);
        }
    }

    private async Task EditCoreAsync(Func<IPdfDocument, Task> edit, IReadOnlyList<int>? select)
    {
        if (Document is not { } document)
        {
            return;
        }

        await edit(document);
        AfterEdit(document, select);
    }

    private void AfterEdit(IPdfDocument document, IReadOnlyList<int>? select)
    {
        if (select is not null)
        {
            _scans = null; // xoay, xoá, thêm trang: chữ trợ lý AI đã đọc từ ảnh có thể không còn đúng chỗ
        }

        ContentVersion++; // vùng xem phải biết số trang mới trước khi chuyển trang
        SelectedPages = select ?? [Math.Min(CurrentPage, document.Pages.Count - 1)];
        if (!SelectedPages.Contains(CurrentPage))
        {
            CurrentPage = SelectedPages[0];
        }

        NotifyEdited();
        if (document.HasUnsavedChanges)
        {
            recovery.Changed(document);
        }
        else
        {
            recovery.ClearAsync().FireAndForget(); 
        }
    }

    [RelayCommand(CanExecute = nameof(HasSelectedPages))]
    private Task RotateLeftAsync() => RotateAsync(-1);

    [RelayCommand(CanExecute = nameof(HasSelectedPages))]
    private Task RotateRightAsync() => RotateAsync(1);

    private Task RotateAsync(int quarterTurns)
    {
        var pages = SelectedPages;
        return CanEdit && HasSelectedPages ? EditAsync(d => d.RotatePagesAsync(pages, quarterTurns), "Không xoay được trang", pages) : Task.CompletedTask;
    }

    [RelayCommand(CanExecute = nameof(HasSelectedPages))]
    private async Task DeletePagesAsync()
    {
        var pages = SelectedPages;
        if (pages.Count == 0 || !CanEdit || IsBusy || !await CommitTextAsync() || Document is not { } document)
        {
            return;
        }

        if (pages.Count >= document.Pages.Count)
        {
            Toast.Warning("Không xoá được", "File phải còn ít nhất một trang.");
            return;
        }

        var left = document.Pages.Count - pages.Count;
        await EditAsync(d => d.DeletePagesAsync(pages), "Không xoá được trang", [Math.Min(pages[0], left - 1)]);
        if (document.Pages.Count == left)
        {
            Toast.Info($"Đã xoá {pages.Count} trang", "Bấm Ctrl+Z để lấy lại.");
        }
    }

    /// <summary>Đưa các trang đang chọn tới trước trang ở <paramref name="position"/>.</summary>
    public Task MovePagesAsync(int position)
    {
        var pages = SelectedPages;
        var first = position - pages.Count(i => i < position);
        var contiguous = pages[^1] - pages[0] == pages.Count - 1;
        return !CanEdit || (contiguous && first == pages[0])
            ? Task.CompletedTask // thả lại chỗ cũ
            : EditAsync(d => d.MovePagesAsync(pages, position), "Không chuyển được trang", [.. Enumerable.Range(first, pages.Count)]);
    }

    /// <summary>Lưu vào chỗ đã lưu lần trước. Lần đầu thì hỏi: lưu thành file mới (mặc định), hay thay file gốc (BR01).</summary>
    [RelayCommand]
    private async Task SaveAsync()
    {
        if (await CommitTextAsync() && await CanSaveAsync())
        {
            await RunBusyAsync(SaveCoreAsync, "Không lưu được");
        }
    }

    [RelayCommand]
    private async Task SaveAsAsync()
    {
        if (await CommitTextAsync() && await CanSaveAsync())
        {
            await RunBusyAsync(SaveNewCoreAsync, "Không lưu được");
        }
    }

    /// <summary>Chỉ trả về true khi đã lưu xong.</summary>
    private async Task<bool> SaveCoreAsync()
    {
        if (Document is not { } document)
        {
            return false;
        }

        var path = _savedPath ?? document.Path;
        if (IsOriginal(path) && !_overwriteAgreed)
        {
            if (!File.Exists(path)) // file mới tạo, chưa có trên đĩa
            {
                return await SaveNewCoreAsync();
            }

            switch (await AppNavigator.ChooseAsync("Thay thế file gốc?", "Bạn sẽ không lấy lại được bản cũ.", "Lưu thành file mới", "Thay thế", kind: MessageKind.Replace))
            {
                case null:
                    return false;
                case true:
                    return await SaveNewCoreAsync();
            }
        }

        return await WriteAsync(document, path);
    }

    private bool IsOriginal(string path) => Document is { } document
        && string.Equals(Path.GetFullPath(path), Path.GetFullPath(document.Path), StringComparison.OrdinalIgnoreCase);

    /// <summary>Hỏi nơi lưu rồi ghi. Chỉ trả về true khi đã lưu xong.</summary>
    private async Task<bool> SaveNewCoreAsync()
    {
        if (Document is not { } document)
        {
            return false;
        }

        var suggested = _savedPath is { } last && !IsOriginal(last) ? last : SuggestPath(document.Path);
        while (true)
        {
            var path = await SavePdfDialog.ShowAsync(Path.GetDirectoryName(suggested)!, Path.GetFileName(suggested));
            if (path is null)
            {
                return false;
            }

            suggested = path;
            if (tabs.Find(path, except: this) is not null)
            {
                Toast.Warning("Chọn tên khác", $"“{Path.GetFileName(path)}” đang mở ở tab khác.");
                continue;
            }

            if (IsOriginal(path) && File.Exists(path) && !await AppNavigator.ConfirmAsync("Thay thế file gốc?", "Bạn sẽ không lấy lại được bản cũ.", "Thay thế", "Chọn tên khác", destructive: true, kind: MessageKind.Replace))
            {
                continue;
            }

            return await WriteAsync(document, path);
        }
    }

    private async Task<bool> WriteAsync(IPdfDocument document, string path)
    {
        PdfSaveStatus status;
        _isSaving = true;
        try
        {
            status = await document.SaveAsync(path);
        }
        finally
        {
            _isSaving = false;
        }

        if (status == PdfSaveStatus.Success)
        {
            _savedPath = path;
            _overwriteAgreed |= IsOriginal(path);
            await recovery.ClearAsync();
            recent.Add(path);
            OnPropertyChanged(nameof(FileName));
            OnPropertyChanged(nameof(FolderText));
            NotifyEdited();
            Toast.Show(ToastKind.Success, "Đã lưu", Path.GetFileName(path), 8000, "Mở thư mục", () => PdfExporter.ShowInFolder(path));
            return true;
        }

        Log.Warning("Lưu PDF không được: {Status}", status);
        Toast.Error("Không lưu được", status switch
        {
            PdfSaveStatus.FileInUse => "File đang mở ở chương trình khác. Hãy đóng file đó hoặc lưu tên khác.",
            PdfSaveStatus.DiskFull => "Ổ đĩa đã đầy. Hãy xoá bớt hoặc lưu sang ổ khác.",
            PdfSaveStatus.AccessDenied => "Bạn không có quyền ghi vào đây, hoặc file đích là file chỉ đọc. Hãy chọn nơi khác.",
            _ => "Không ghi được vào nơi đã chọn. Hãy chọn nơi khác.",
        });
        return false;
    }

    [RelayCommand]
    private async Task PrintAsync()
    {
        if (IsBusy || !await CommitTextAsync()
            || !await EnsureAsync("File cấm in", "File này không cho in. Nhập mật khẩu chủ sở hữu để in.", d => d.CanPrint))
        {
            return;
        }

        await RunBusyAsync(async () =>
        {
            if (Document is { } document && await PdfPrinter.PrintAsync(document, FileName, CurrentPage) is > 0 and var pages)
            {
                Toast.Success($"Đã gửi {pages} trang tới máy in");
            }
        }, "Không in được");
    }

    /// <summary>Hỏi có mở lại một bản sao lưu không. false là để sau: ngừng hỏi, giữ nguyên các bản còn lại.</summary>
    public async Task<bool> RecoverAsync(RecoveryStore.Entry entry)
    {
        var answered = false;
        await RunBusyAsync(async () =>
        {
            var answer = await AppNavigator.ChooseAsync("Khôi phục file đang sửa?",
                $"Lần trước phần mềm bị tắt khi “{Path.GetFileName(entry.OriginalPath)}” chưa được lưu. Bản sửa lúc {entry.Time:HH:mm dd/MM/yyyy} vẫn còn.", "Khôi phục", "Bỏ bản này", "Để sau", MessageKind.Restore);
            if (answer == false)
            {
                RecoveryStore.Delete(entry);
                answered = true;
            }
            else if (answer == true && await OpenBackupAsync(entry) is { } document)
            {
                await ShowAsync(document, page: 0);
                await recovery.AdoptAsync(entry);
                answered = true;
            }
        }, "Không khôi phục được");
        return answered;
    }

    // File gốc có mật khẩu thì bản sao lưu cũng có. Đã sửa được tức là khi đó dùng đủ quyền, nên phải mở lại bằng đúng quyền đó.
    private async Task<IPdfDocument?> OpenBackupAsync(RecoveryStore.Entry entry)
    {
        string? password = null;
        while (true)
        {
            var result = await engine.OpenBackupAsync(entry.Backup, entry.OriginalPath, password);
            if (result is { Status: PdfOpenStatus.Success, Document: { CanEdit: true } document })
            {
                return document;
            }

            if (result.Document is { } limited)
            {
                await limited.DisposeAsync();
            }

            if (result.Status is not (PdfOpenStatus.Success or PdfOpenStatus.PasswordRequired))
            {
                Toast.Error("Không khôi phục được", "Bản sao lưu bị hỏng hoặc không đọc được.");
                return null;
            }

            password = await AppNavigator.PromptPasswordAsync("File có mật khẩu", $"Nhập mật khẩu của “{Path.GetFileName(entry.OriginalPath)}” (mật khẩu chủ sở hữu, nếu file cấm sửa).",
                password is null ? null : "Mật khẩu không đúng. Hãy nhập lại.");
            if (password is null)
            {
                return null;
            }
        }
    }

    // Tên cũ thêm "_da-sua"; đã có file tên đó thì thêm số để không gợi ý đè lên.
    private static string SuggestPath(string original)
    {
        if (!File.Exists(original)) // file mới tạo
        {
            return original;
        }

        var folder = Path.GetDirectoryName(original)!;
        var name = Path.GetFileNameWithoutExtension(original);
        var stem = name.EndsWith("_da-sua", StringComparison.OrdinalIgnoreCase) ? name : name + "_da-sua";
        var path = Path.Combine(folder, stem + ".pdf");
        for (var i = 2; File.Exists(path); i++)
        {
            path = Path.Combine(folder, $"{stem} ({i}).pdf");
        }

        return path;
    }

    /// <summary>Có thay đổi chưa lưu thì hỏi Lưu / Không lưu / Huỷ. true là được phép bỏ file đang mở.</summary>
    private async Task<bool> ConfirmDiscardAsync() =>
        !HasUnsavedChanges || await AppNavigator.AskSaveAsync("Lưu thay đổi trước khi đóng?", FileName) switch
        {
            true => await SaveCoreAsync(),
            false => true,
            null => false,
        };

    /// <summary>Đang ghi file, hoặc có thay đổi chưa lưu: chưa được đóng cửa sổ ngay.</summary>
    public bool MustAskBeforeClose => _isSaving || HasUnsavedChanges || IsEditingText;

    /// <summary>true là đóng cửa sổ được. Đang có hộp thoại khác hoặc đang ghi file thì trả về false.</summary>
    public async Task<bool> ConfirmCloseAsync()
    {
        if (!await CommitTextAsync())
        {
            return false;
        }

        var close = false;
        await RunBusyAsync(async () => close = await ConfirmDiscardAsync(), "Không lưu được");
        return close;
    }

    /// <summary>Người dùng đã trả lời xong, cửa sổ sắp đóng: không cần bản sao lưu nữa.</summary>
    public Task ForgetBackupAsync() => recovery.ClearAsync();

    private void NotifyEdited()
    {
        OnPropertyChanged(nameof(CanUndo));
        OnPropertyChanged(nameof(CanRedo));
        OnPropertyChanged(nameof(HasUnsavedChanges));
        OnPropertyChanged(nameof(PageText));
        OnPropertyChanged(nameof(PageCountText));
    }

    [RelayCommand]
    private void ZoomIn() => Zoom = ZoomSteps.FirstOrDefault(z => z > Zoom + 0.001, ZoomSteps[^1]);

    [RelayCommand]
    private void ZoomOut() => Zoom = ZoomSteps.LastOrDefault(z => z < Zoom - 0.001, ZoomSteps[0]);

    [RelayCommand]
    private void ResetZoom() => Zoom = 1;
}
