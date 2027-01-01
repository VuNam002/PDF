using PdfTricc.Application.Common.Models;
using PdfTricc.Features.Editor.Views;

namespace PdfTricc.Features.Editor.Pages;

/// <summary>Các việc chủ yếu gọi bằng phím tắt.</summary>
public sealed partial class EditorPageViewModel
{
    private (double X, double Y) _pendingNudge;
    private bool _nudging;

    /// <summary>true là vừa cả trang, false là vừa bề ngang.</summary>
    public event EventHandler<bool>? FitRequested;

    [RelayCommand]
    private void FitPage() => FitRequested?.Invoke(this, true);

    [RelayCommand]
    private void FitWidth() => FitRequested?.Invoke(this, false);

    [RelayCommand]
    private Task ShowShortcutsAsync() => ShortcutsDialog.ShowAsync();

    /// <summary>Nhích mục đang chọn. Giữ phím thì các lần nhích tới trong lúc đang ghi được gộp vào một lần.</summary>
    public async Task NudgeAsync(double x, double y)
    {
        if (!CanCut || (IsBusy && !_nudging))
        {
            return;
        }

        _pendingNudge = (_pendingNudge.X + x, _pendingNudge.Y + y);
        if (_nudging)
        {
            return;
        }

        _nudging = true;
        try
        {
            while (_pendingNudge != default && Selection is { } selection && Document is { } document)
            {
                var (size, before, by) = (document.Pages[selection.Page], selection.Bounds, _pendingNudge);
                _pendingNudge = default;
                var to = before with { X = Move(before.X, by.X, size.Width - before.Width), Y = Move(before.Y, by.Y, size.Height - before.Height) };
                if (to != before)
                {
                    await TransformAsync(selection, to);
                }
            }
        }
        finally
        {
            _pendingNudge = default;
            _nudging = false;
        }

        // Không ra khỏi trang (BR07); mục vốn đã thò ra ngoài thì không bị kéo giật vào.
        static double Move(double at, double by, double last) => by > 0 ? Math.Max(at, Math.Min(at + by, last)) : by < 0 ? Math.Min(at, Math.Max(at + by, 0)) : at;
    }

    /// <summary>Chọn mục kế tiếp trên trang, theo thứ tự đọc.</summary>
    public async Task SelectNextAsync(int step)
    {
        if (IsBusy || Selection is not { } selection)
        {
            return;
        }

        var items = (await ReadItemsAsync(selection.Page)).OrderBy(i => Math.Round(i.Bounds.Y / 4)).ThenBy(i => i.Bounds.X).ToList();
        var at = items.FindIndex(i => i.Objects.SequenceEqual(selection.Items[0].Objects));
        if (items.Count > 0 && ReferenceEquals(Selection, selection))
        {
            Selection = new ItemSelection(selection.Page, [items[at < 0 ? 0 : (at + step + items.Count) % items.Count]]);
        }
    }

    /// <summary>Mở ô gõ ngay tại dòng chữ đang chọn.</summary>
    public async Task EditSelectedAsync()
    {
        if (Picked is not null)
        {
            await EditPickedAsync();
            return;
        }

        if (IsBusy || !CanEdit || Selection is not { Page: var page } || SelectedTexts is not { Count: > 0 } texts)
        {
            return;
        }

        var bounds = texts[0].Bounds;
        Selection = null;
        Tool = EditorTool.EditText;
        await BeginTextAsync(page, bounds.X + bounds.Width / 2, bounds.Y + bounds.Height / 2);
    }

    /// <summary>Nhân đôi mục đang chọn mà không đụng tới bộ nhớ tạm; không chọn gì thì nhân đôi trang.</summary>
    [RelayCommand]
    private async Task DuplicateAsync()
    {
        if (IsBusy || !CanEdit)
        {
            return;
        }

        if (Selection is not { } selection)
        {
            await DuplicatePagesAsync();
            return;
        }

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

            var clip = await document.CopyItemsAsync(selection.Page, selection.Items);
            var (size, before) = (document.Pages[selection.Page], clip.Bounds);
            var to = before with
            {
                X = before.Right + Nudge <= size.Width ? before.X + Nudge : Math.Max(0, before.X - Nudge),
                Y = before.Bottom + Nudge <= size.Height ? before.Y + Nudge : Math.Max(0, before.Y - Nudge),
            };
            if (await document.PasteAsync([selection.Page], clip, to) is not { } items)
            {
                ExplainUnsafe();
                return;
            }

            AfterEdit(document, null);
            Selection = new ItemSelection(selection.Page, items);
        }, "Không nhân đôi được");
    }

    /// <summary>Ctrl+Shift+C: nhớ định dạng của chữ đang chọn.</summary>
    [RelayCommand]
    private void KeepStyle()
    {
        if (NeedText())
        {
            _copiedStyle = TextStyle;
            Toast.Info("Đã sao chép định dạng", "Chọn chữ khác rồi bấm Ctrl+Shift+V.");
        }
    }

    /// <summary>Ctrl+Shift+V: áp định dạng đã nhớ cho mọi chữ đang chọn.</summary>
    [RelayCommand]
    private async Task ApplyStyleAsync()
    {
        if (IsBusy || !NeedText())
        {
            return;
        }

        if (_copiedStyle is not { } style)
        {
            Toast.Info("Chưa sao chép định dạng", "Chọn chữ mẫu rồi bấm Ctrl+Shift+C trước.");
            return;
        }

        await RewriteSelectionAsync(l => new PdfTextRewrite(l.Text, Difference(l.Style, style)), ask: true);
    }

    /// <summary>chữ thường → Hoa Đầu Mỗi Từ → CHỮ HOA → chữ thường.</summary>
    [RelayCommand]
    private async Task CycleCaseAsync()
    {
        if (!IsBusy && NeedText())
        {
            string? mode = null;
            await RewriteSelectionAsync(l => new PdfTextRewrite(PdfFormat.ChangeCase(l.Text, mode ??= PdfFormat.NextCase(l.Text)), PdfTextChange.None), ask: true);
        }
    }

    /// <summary>Chuyển trang; vượt quá thì dừng ở trang đầu hoặc trang cuối.</summary>
    public void TurnTo(int page)
    {
        if (Document is { } document && !IsEditingText)
        {
            page = Math.Clamp(page, 0, document.Pages.Count - 1);
            SelectedPages = [page];
            CurrentPage = page;
        }
    }

    [RelayCommand]
    private async Task CloseFileAsync()
    {
        if (Document is null || IsBusy || !await CommitTextAsync())
        {
            return;
        }

        await RunBusyAsync(async () =>
        {
            if (Document is not { } old || !await ConfirmDiscardAsync())
            {
                return;
            }

            await recovery.ClearAsync();
            _savedPath = null;
            _overwriteAgreed = false;
            CloseFind();
            _texts.Clear();
            Tool = EditorTool.Select;
            CanEdit = false;
            Document = null;
            ForgetDocumentItems();
            SelectedPages = [0];
            CurrentPage = 0;
            NotifyViewOnly();
            NotifyEdited();
            tabs.Remove(this);
            await old.DisposeAsync();
        }, "Không đóng được file");
    }
}
