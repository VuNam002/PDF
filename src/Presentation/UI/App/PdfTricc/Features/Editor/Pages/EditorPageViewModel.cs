using PdfTricc.Application.Common.Interfaces;
using PdfTricc.Application.Common.Models;
using PdfTricc.Features.Editor.Services;
using PdfTricc.Features.Editor.Views;
using PdfTricc.Features.Home.Services;

namespace PdfTricc.Features.Editor.Pages;

public sealed partial class EditorPageViewModel(
    IAppNavigator appNavigator, IPdfEngine engine, RecoveryStore recovery, PdfOpener opener, PdfExporter exporter, RecentFiles recent) : BaseViewModel(appNavigator)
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
    [NotifyPropertyChangedFor(nameof(CanSelect))]
    private IPdfDocument? _document;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(PageText))]
    private int _currentPage;

    /// <summary>Các trang đang chọn ở cột trái (chỉ số từ 0, tăng dần). Thao tác trang áp dụng cho các trang này.</summary>
    [ObservableProperty]
    private IReadOnlyList<int> _selectedPages = [0];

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

    public string FileName => Document is null ? string.Empty : Path.GetFileName(_savedPath ?? Document.Path);

    public string PageText => Document is null ? string.Empty : $"Trang {CurrentPage + 1} / {Document.Pages.Count}";

    public string PageCountText => Document is null ? string.Empty : $"/ {Document.Pages.Count}";

    public string ZoomText => $"{Zoom * 100:0}%";

    public bool IsViewOnly => HasDocument && !CanEdit;

    public string ViewOnlyText => Document is { CanEdit: false }
        ? "File này không cho chỉnh sửa. Nhập mật khẩu chủ sở hữu để sửa."
        : "File này đã được ký số, đang ở chế độ chỉ xem.";

    public string ViewOnlyAction => Document is { CanEdit: false } ? "Nhập mật khẩu" : "Cho phép sửa";

    [RelayCommand]
    private Task OpenAsync() => PickAndOpenAsync();

    /// <summary>true là đã mở một file khác.</summary>
    public async Task<bool> PickAndOpenAsync()
    {
        var before = Document;
        if (!IsBusy && await CommitTextAsync() && await PdfOpener.PickAsync() is { } path)
        {
            await OpenFileAsync(path);
        }

        return Document is not null && !ReferenceEquals(Document, before);
    }

    /// <summary>File mới có một trang trắng; chỉ thành file trên đĩa khi người dùng lưu.</summary>
    public async Task NewFileAsync()
    {
        if (!IsBusy && await CommitTextAsync())
        {
            await RunBusyAsync(async () =>
            {
                var path = PdfExporter.FreePath(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "Tài liệu mới", ".pdf");
                await ShowAsync(await engine.CreateAsync(path), page: 0);
            }, "Không tạo được file mới");
        }
    }

    public async Task OpenFileAsync(string path)
    {
        if (await CommitTextAsync())
        {
            await RunBusyAsync(() => OpenCoreAsync(path), "Không mở được file");
        }
    }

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

        await AppNavigator.NavigateAsync(RouteNames.Editor); // có thể đang mở từ trang chủ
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
        CanEdit = document is { CanEdit: true, IsSigned: false };
        Document = document;
        ForgetDocumentItems();
        NotifyViewOnly();
        NotifyEdited();
        if (old is not null)
        {
            await old.DisposeAsync();
        }

        if (document is { CanEdit: true, IsSigned: true })
        {
            await ConfirmSignedAsync();
        }
    }

    private async Task ConfirmSignedAsync() => CanEdit = await AppNavigator.ConfirmAsync(
        "File đã ký số", "File này đã được ký số. Nếu bạn sửa, chữ ký số sẽ mất hiệu lực. Vẫn sửa?", "Vẫn sửa", "Chỉ xem");

    /// <summary>Nút trên dải "chỉ xem": nhập mật khẩu chủ sở hữu, hoặc đồng ý sửa file đã ký.</summary>
    [RelayCommand]
    private Task UnlockAsync() => RunBusyAsync(async () =>
    {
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

    [RelayCommand]
    private Task RotateLeftAsync() => RotateAsync(-1);

    [RelayCommand]
    private Task RotateRightAsync() => RotateAsync(1);

    private Task RotateAsync(int quarterTurns)
    {
        var pages = SelectedPages;
        return CanEdit ? EditAsync(d => d.RotatePagesAsync(pages, quarterTurns), "Không xoay được trang", pages) : Task.CompletedTask;
    }

    [RelayCommand]
    private async Task DeletePagesAsync()
    {
        var pages = SelectedPages;
        if (!CanEdit || IsBusy || !await CommitTextAsync() || Document is not { } document)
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

    [RelayCommand]
    private async Task MergeAsync()
    {
        if (CanEdit && !IsBusy && await CommitTextAsync() && await PdfOpener.PickAsync(PdfOpener.Options("Chọn file có trang cần ghép", ".pdf")) is { } path)
        {
            await MergeFileAsync(path);
        }
    }

    public Task MergeFileAsync(string path) => RunBusyAsync(async () =>
    {
        if (Document is not { } document || await opener.OpenForCopyAsync(path) is not { } source)
        {
            return;
        }

        await using (source)
        {
            if (await MergePagesDialog.ShowAsync(source, document.Pages.Count, CurrentPage) is not var (pages, position))
            {
                return;
            }

            // So khổ giấy không kể hướng: A4 ngang và A4 dọc là cùng khổ.
            static (int, int) Paper(PdfPageSize s) => ((int)Math.Round(Math.Min(s.Width, s.Height) / 5), (int)Math.Round(Math.Max(s.Width, s.Height) / 5));
            var known = document.Pages.Select(Paper).ToHashSet();
            var differs = pages.Any(i => !known.Contains(Paper(source.Pages[i])));
            await EditCoreAsync(d => d.InsertPagesAsync(source, pages, position), [.. Enumerable.Range(position, pages.Count)]);
            if (differs)
            {
                Toast.Warning($"Đã ghép {pages.Count} trang", "Có trang ghép khác khổ giấy với file này. Khổ gốc được giữ nguyên.");
            }
            else
            {
                Toast.Success($"Đã ghép {pages.Count} trang");
            }
        }
    }, "Không ghép được trang");

    /// <summary>Lưu vào chỗ đã lưu lần trước. Lần đầu thì hỏi: lưu thành file mới (mặc định), hay thay file gốc (BR01).</summary>
    [RelayCommand]
    private async Task SaveAsync()
    {
        if (await CommitTextAsync())
        {
            await RunBusyAsync(SaveCoreAsync, "Không lưu được");
        }
    }

    [RelayCommand]
    private async Task SaveAsAsync()
    {
        if (await CommitTextAsync())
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

            switch (await AppNavigator.ChooseAsync("Thay thế file gốc?", "Thay thế file gốc? Bạn sẽ không lấy lại được bản cũ.", "Lưu thành file mới", "Thay thế"))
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
            if (IsOriginal(path) && File.Exists(path) && !await AppNavigator.ConfirmAsync("Ghi đè file gốc", "Thay thế file gốc? Bạn sẽ không lấy lại được bản cũ.", "Thay thế", "Chọn tên khác", destructive: true))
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

    /// <summary>Lần chạy trước tắt đột ngột khi đang sửa thì hỏi có mở lại không (F15).</summary>
    public Task RecoverAsync() => RunBusyAsync(async () =>
    {
        var leftovers = recovery.FindLeftovers();
        while (leftovers.Count > 0)
        {
            var entry = leftovers[0];
            var answer = await AppNavigator.ChooseAsync("Khôi phục file đang sửa?",
                $"Lần trước phần mềm bị tắt khi “{Path.GetFileName(entry.OriginalPath)}” chưa được lưu. Bản sửa lúc {entry.Time:HH:mm dd/MM/yyyy} vẫn còn.", "Khôi phục", "Bỏ bản này", "Để sau");
            if (answer == false)
            {
                RecoveryStore.Delete(entry);
                leftovers.RemoveAt(0);
                continue;
            }

            if (answer == true && await OpenBackupAsync(entry) is { } document)
            {
                await ShowAsync(document, page: 0);
                await recovery.AdoptAsync(entry);
                leftovers.RemoveAt(0);
            }

            break;
        }

        leftovers.ForEach(RecoveryStore.Release); // lần mở sau hỏi tiếp
    }, "Không khôi phục được");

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
        !HasUnsavedChanges || await AppNavigator.AskSaveAsync("Có thay đổi chưa lưu", $"Lưu thay đổi trong “{FileName}” trước khi đóng?") switch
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
        if (close)
        {
            await recovery.ClearAsync();
        }

        return close;
    }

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
