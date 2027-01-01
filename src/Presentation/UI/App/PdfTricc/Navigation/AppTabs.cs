using PdfTricc.Features.AiChat.Services;
using PdfTricc.Features.AiChat.Views;
using PdfTricc.Features.Editor.Services;

namespace PdfTricc;

/// <summary>
/// Các tab đang mở. Mỗi file có màn chỉnh sửa, lịch sử hoàn tác và bản sao lưu riêng, nên chuyển tab không mất gì.
/// Trang chủ có nhiều nhất một tab; mở file từ trang chủ thì file thế chỗ tab đó.
/// </summary>
public sealed class AppTabs(IServiceProvider services, NavigationRoutes routes)
{
    private readonly List<AppTab> _items = [];
    private readonly Dictionary<string, ChatDock> _docks = []; // trang chủ, chuyển đổi dùng lại một màn nên khung bọc cũng phải dùng lại
    private bool _isOpening;
    private bool _isClosing;
    private int _newWords;

    public IReadOnlyList<AppTab> Items => _items;

    public AppTab? Active { get; private set; }

    /// <summary>Thêm, bớt tab hoặc đổi tab đang xem.</summary>
    public event EventHandler? Changed;

    /// <summary>Đang mở gì, để ghi nhật ký; không có tên file vì nhật ký được gửi đi.</summary>
    public string Describe() => Active is not { } tab ? "chưa có tab" : tab.Editor is { Document: { } document } editor
        ? $"{_items.Count} tab, đang xem trang {editor.CurrentPage + 1}/{document.Pages.Count}, phóng {editor.Zoom * 100:0}%, công cụ {editor.Tool}"
        : $"{_items.Count} tab, đang ở {tab.Route}";

    // ---- Chuyển ----

    /// <summary>false là chưa rời tab đang xem được, vì chữ đang gõ chưa ghi vào trang được.</summary>
    public async Task<bool> SelectAsync(AppTab tab)
    {
        if (tab == Active)
        {
            return true;
        }

        if (!await LeaveAsync() || !_items.Contains(tab))
        {
            return false;
        }

        Activate(tab);
        return true;
    }

    /// <param name="step">1 là tab kế bên phải, -1 là bên trái; hết thì vòng lại.</param>
    public Task SelectNextAsync(int step) => _items.Count < 2 || Active is null
        ? Task.CompletedTask
        : SelectAsync(_items[(_items.IndexOf(Active) + step + _items.Count) % _items.Count]);

    /// <summary>Mở trang chủ; đang có tab của nó thì chuyển tới.</summary>
    public async Task OpenPageAsync(string route)
    {
        if (_items.Find(t => t.Route == route) is { } open)
        {
            await SelectAsync(open);
        }
        else if (await LeaveAsync())
        {
            AddPage(route);
        }
    }

    private void AddPage(string route)
    {
        if (!routes.TryGet(route, out var type, out var title))
        {
            Log.Warning("Route not found: {Route}", route);
            return;
        }

        var view = (View)services.GetRequiredService(type);
        if (!_docks.TryGetValue(route, out var dock))
        {
            _docks[route] = dock = new ChatDock(view, () => services.GetRequiredService<Assistant>().FileChat()); // trợ lý làm việc với file trên máy
        }

        var tab = new AppTab(route, title, view, host: dock);
        _items.Add(tab);
        Activate(tab);
    }

    private async Task<bool> LeaveAsync()
    {
        if (Active?.Editor is { } editor)
        {
            if (!await editor.CommitTextAsync())
            {
                return false;
            }

            editor.AutoScroll = 0;
        }

        return true;
    }

    private void Activate(AppTab tab)
    {
        Active = tab;
        foreach (var item in _items)
        {
            item.IsActive = item == tab;
        }

        tab.Editor?.TakeSharedClip();
        Changed?.Invoke(this, EventArgs.Empty);
        tab.Word?.Editor?.FocusText();
    }

    /// <summary>Vừa kích hoạt: mở khoá các file đang mở sẵn.</summary>
    public void OnLicenseChanged() => _items.ForEach(t => t.Editor?.OnLicenseChanged());

    // ---- Mở file ----

    /// <summary>true là file cuối trong danh sách đang hiện. File đã mở sẵn thì chỉ chuyển tới tab của nó.</summary>
    public async Task<bool> OpenFilesAsync(IReadOnlyList<string> paths)
    {
        if (_isOpening || !await LeaveAsync())
        {
            return false;
        }

        _isOpening = true; // bấm đúp ở danh sách file gần đây không được mở hai lần
        try
        {
            var shown = false;
            foreach (var path in paths)
            {
                if (Find(path) is { } open)
                {
                    shown = await SelectAsync(open);
                    continue;
                }

                var size = File.Exists(path) ? new FileInfo(path).Length : 0;
                if (!MemoryGuard.HasRoomFor(size))
                {
                    Log.Warning("Không mở file {Size} byte vì thiếu bộ nhớ; {Memory}", size, MemoryGuard.Describe());
                    services.GetRequiredService<IToastService>().Warning("Không đủ bộ nhớ để mở thêm file", "Hãy đóng bớt tab hoặc phần mềm khác rồi mở lại.");
                    return shown;
                }

                if (string.Equals(Path.GetExtension(path), ".docx", StringComparison.OrdinalIgnoreCase))
                {
                    shown = await services.GetRequiredService<WordPageViewModel>().OpenFileAsync(path);
                    Log.Information("Mở file Word {Size} byte", size);
                    continue;
                }

                var editor = services.GetRequiredService<EditorPageViewModel>();
                await editor.OpenFileAsync(path);
                Log.Information("Mở file {Size} byte, {Pages} trang", size, editor.Document?.Pages.Count ?? 0);
                shown = editor.HasDocument;
            }

            return shown;
        }
        finally
        {
            _isOpening = false;
        }
    }

    public async Task PickAndOpenAsync()
    {
        if (await LeaveAsync() && await PdfOpener.PickManyAsync() is { Count: > 0 } paths)
        {
            await OpenFilesAsync(paths);
        }
    }

    public async Task NewFileAsync()
    {
        if (await services.GetRequiredService<LicenseDialog>().AllowAsync() && await LeaveAsync())
        {
            await services.GetRequiredService<EditorPageViewModel>().NewFileAsync();
        }
    }

    public async Task PickWordAsync()
    {
        if (await LeaveAsync() && await PdfOpener.PickManyAsync(PdfOpener.Options("Mở file Word", ".docx")) is { Count: > 0 } paths)
        {
            await OpenFilesAsync(paths);
        }
    }

    public async Task NewWordAsync()
    {
        if (await services.GetRequiredService<LicenseDialog>().AllowAsync() && await LeaveAsync())
        {
            _newWords++;
            await services.GetRequiredService<WordPageViewModel>().NewFileAsync(_newWords);
        }
    }

    /// <summary>Hiện một file: lần đầu thì tạo tab cho nó.</summary>
    public void Show(EditorPageViewModel editor)
    {
        if (_items.Find(t => t.Editor == editor) is { } open)
        {
            Activate(open);
            return;
        }

        Add(new AppTab(RouteNames.Editor, string.Empty, new EditorPage(editor), editor));
    }

    public void Show(WordPageViewModel word)
    {
        var page = new WordPage(word);
        Add(new AppTab(RouteNames.Word, string.Empty, page, word: word, host: new ChatDock(page, () => services.GetRequiredService<Assistant>().WordChat(word), WordPage.StatusHeight)));
    }

    private void Add(AppTab tab)
    {
        var at = Active is null ? _items.Count : _items.IndexOf(Active);
        if (Active?.Route == RouteNames.Home)
        {
            _items[at] = tab;
        }
        else
        {
            _items.Insert(Math.Min(at + 1, _items.Count), tab);
        }

        Activate(tab);
    }

    /// <summary>Tab đang mở file này, không kể tab của <paramref name="except"/>.</summary>
    public AppTab? Find(string path, BaseViewModel? except = null) => _items.Find(t =>
        t.Path is { } open && (except is null || (t.Editor != except && t.Word != except)) && string.Equals(Path.GetFullPath(open), Path.GetFullPath(path), StringComparison.OrdinalIgnoreCase));

    /// <summary>Lần chạy trước tắt đột ngột khi đang sửa thì hỏi có mở lại không, từng file một (F15).</summary>
    public async Task RecoverAsync()
    {
        var left = services.GetRequiredService<RecoveryStore>().FindLeftovers();
        try
        {
            while (left.Count > 0 && await (left[0].IsWord ? services.GetRequiredService<WordPageViewModel>().RecoverAsync(left[0]) : services.GetRequiredService<EditorPageViewModel>().RecoverAsync(left[0])))
            {
                left.RemoveAt(0);
            }
        }
        finally
        {
            left.ForEach(RecoveryStore.Release); // lần mở sau hỏi tiếp
        }
    }

    // ---- Đóng ----

    public async Task CloseAsync(AppTab tab)
    {
        if (tab.Word is { } word)
        {
            if ((!word.MustAskBeforeClose || await SelectAsync(tab)) && await word.ConfirmCloseAsync())
            {
                Remove(tab);
                word.Shutdown();
            }

            return;
        }

        if (tab.Editor is not { } editor)
        {
            if (tab != Active || await LeaveAsync())
            {
                Remove(tab);
            }

            return;
        }

        // Phải thấy file nào thì mới trả lời được câu hỏi lưu hay không.
        if (!editor.MustAskBeforeClose || await SelectAsync(tab))
        {
            await editor.CloseFileCommand.ExecuteAsync(null);
        }
    }

    public Task CloseAsync(WordPageViewModel word) => _items.Find(t => t.Word == word) is { } tab ? CloseAsync(tab) : Task.CompletedTask;

    public void Remove(EditorPageViewModel editor)
    {
        if (_items.Find(t => t.Editor == editor) is { } tab)
        {
            Remove(tab);
        }
    }

    private void Remove(AppTab tab)
    {
        var at = _items.IndexOf(tab);
        if (at < 0 || (_items.Count == 1 && tab.Route == RouteNames.Home))
        {
            return;
        }

        _items.RemoveAt(at);
        if (_items.Count == 0)
        {
            AddPage(RouteNames.Home);
        }
        else
        {
            Activate(tab == Active ? _items[Math.Min(at, _items.Count - 1)] : Active!);
        }
    }

    private ConvertPageViewModel Converter => services.GetRequiredService<ConvertPageViewModel>();

    /// <summary>Có file đang ghi, đang chuyển đổi hoặc có thay đổi chưa lưu: chưa được đóng cửa sổ ngay.</summary>
    public bool MustAskBeforeClose => Converter.IsBusy || _items.Exists(MustAsk);

    private static bool MustAsk(AppTab tab) => tab.Editor is { MustAskBeforeClose: true } || tab.Word is { MustAskBeforeClose: true };

    /// <summary>Hỏi lần lượt từng file chưa lưu. true là đóng cửa sổ được.</summary>
    public async Task<bool> ConfirmCloseAsync()
    {
        if (_isClosing)
        {
            return false;
        }

        _isClosing = true;
        try
        {
            if (Converter.IsBusy && !await Converter.ConfirmStopAsync())
            {
                return false;
            }

            foreach (var tab in _items.Where(MustAsk).ToList())
            {
                if (!await SelectAsync(tab) || !await (tab.Word?.ConfirmCloseAsync() ?? tab.Editor!.ConfirmCloseAsync()))
                {
                    return false;
                }
            }

            // Chỉ bỏ bản sao lưu khi mọi file đã được trả lời: bấm Huỷ ở file sau thì file trước vẫn còn mở.
            foreach (var tab in _items)
            {
                if (tab.Editor is { } editor)
                {
                    await editor.ForgetBackupAsync();
                }
                else if (tab.Word is { } word)
                {
                    await word.ForgetBackupAsync();
                }
            }

            return true;
        }
        finally
        {
            _isClosing = false;
        }
    }
}
