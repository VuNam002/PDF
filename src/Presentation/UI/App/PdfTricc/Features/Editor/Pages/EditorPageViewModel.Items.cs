using PdfTricc.Application.Common.Interfaces;
using PdfTricc.Application.Common.Models;
using PdfTricc.Features.Editor.Services;
using PdfTricc.Features.Editor.Views;

namespace PdfTricc.Features.Editor.Pages;

/// <summary>Các mục đang chọn trên một trang.</summary>
/// <param name="Pasted">Vừa dán ra: kéo tới đâu thì "Dán nhiều trang" dán theo chỗ đó.</param>
public sealed record ItemSelection(int Page, IReadOnlyList<PdfPageItem> Items, bool Pasted = false)
{
    public PdfRect Bounds => Items.Select(i => i.Bounds).Aggregate((a, b) => a.Union(b));
}

/// <summary>Chọn, cắt, sao chép, dán, kéo, xoá (UC03); chữ ký và dấu (UC04).</summary>
public sealed partial class EditorPageViewModel
{
    private const string SignatureNoticeKey = "editor.signature-notice";
    private const double Nudge = 12;

    private readonly Dictionary<int, Task<IReadOnlyList<PdfPageItem>>> _items = [];
    private readonly Dictionary<int, int> _pastes = []; // đã dán mấy lần ở trang này, để lần sau đặt lệch đi
    private static SharedClip? _shared; // lần sao chép gần nhất ở bất cứ tab nào
    private readonly object _clipOwner = new();
    private SharedClip? _taken;
    private PdfClip? _clip;
    private PdfPicture? _clipPicture; // chữ ký, dấu: dán được cả sang file khác
    private int _clipPage = -1; // trang gốc còn giữ bản gốc; -1 nếu đã cắt
    private PdfRect? _placed;
    private uint _clipboardVersion;
    private (int Page, double X, double Y)? _lastPress;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasSelection))]
    [NotifyPropertyChangedFor(nameof(CanCut))]
    [NotifyPropertyChangedFor(nameof(CanFormat))]
    private ItemSelection? _selection;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanPasteMany))]
    private bool _hasClip;

    public bool HasSelection => Selection is not null;

    public bool CanCut => HasSelection && CanEdit;

    public bool CanPasteMany => HasClip && CanEdit;

    /// <summary>Chọn được cả khi chỉ xem, miễn là file cho sao chép.</summary>
    public bool CanSelect => Document is not null && (CanEdit || Document.CanCopy);

    private void ClearItems()
    {
        _items.Clear();
        _notes.Clear();
        _inks.Clear();
        (_pickPlan, _marked) = (null, null);
        (Selection, Picked) = (null, null);
    }

    /// <param name="Owner">Tab đã sao chép. Nội dung nằm trong file của tab đó nên tab khác chỉ dùng được hình chữ ký và phần chữ.</param>
    private sealed record SharedClip(object Owner, PdfPicture? Picture, bool HasText, uint Version);

    /// <summary>Tab khác vừa sao chép thì thôi dùng nội dung cũ của tab này, nhận chữ ký hoặc dấu nếu có.</summary>
    public void TakeSharedClip()
    {
        if (_shared is not { } shared || shared.Owner == _clipOwner || shared == _taken)
        {
            return;
        }

        _taken = shared;
        _clip = null;
        _clipPicture = shared.Picture;
        _clipPage = -1;
        _placed = null;
        _pastes.Clear();
        _clipboardVersion = shared.Version;
        HasClip = shared.Picture is not null;
    }

    private void ForgetDocumentItems()
    {
        ClearItems();
        _clip = null; // nội dung đã chép nằm trong file cũ
        HasClip = _clipPicture is not null;
        _clipPage = -1;
        _placed = null;
        _pastes.Clear();
        _lastPress = null;
    }

    public void RememberPress(int page, double x, double y) => _lastPress = (page, x, y);

    private Task<IReadOnlyList<PdfPageItem>> ReadItemsAsync(int page) =>
        Document is not { } document ? Task.FromResult<IReadOnlyList<PdfPageItem>>([])
        : _items.TryGetValue(page, out var items) ? items : _items[page] = document.ReadItemsAsync(page);

    public async Task<PdfPageItem?> FindItemAsync(int page, double x, double y) =>
        (await ReadItemsAsync(page)).LastOrDefault(i => i.IsAt(x, y));

    /// <summary>Chọn mọi mục nằm quá nửa trong khung.</summary>
    public async Task SelectAreaAsync(int page, PdfRect area)
    {
        var items = (await ReadItemsAsync(page)).Where(i => i.Bounds.ShareInside(area) >= 0.5).ToList();
        Selection = items.Count == 0 ? null : new ItemSelection(page, items);
    }

    public void SelectItem(int page, PdfPageItem item, bool toggle)
    {
        if (!toggle || Selection is not { } current || current.Page != page)
        {
            Selection = new ItemSelection(page, [item]);
            return;
        }

        var rest = current.Items.Where(i => !i.Objects.SequenceEqual(item.Objects)).ToList();
        List<PdfPageItem> items = rest.Count == current.Items.Count ? [.. rest, item] : rest;
        Selection = items.Count == 0 ? null : new ItemSelection(page, items);
    }

    [RelayCommand]
    private async Task CopyItemsAsync()
    {
        if (await CopyPickedAsync())
        {
            return;
        }

        if (!IsBusy && Selection is { } selection && await EnsureCanCopyAsync())
        {
            await RunBusyAsync(() => CopyCoreAsync(selection), "Không sao chép được");
        }
    }

    [RelayCommand]
    private async Task CutItemsAsync()
    {
        if (IsBusy || !CanEdit || Selection is not { } selection || !await EnsureCanCopyAsync())
        {
            return;
        }

        await RunBusyAsync(async () =>
        {
            await CopyCoreAsync(selection);
            if (await DeleteCoreAsync(selection))
            {
                _clipPage = -1; // chỗ cũ đã trống, dán lại thì về đúng chỗ
            }
        }, "Không cắt được");
    }

    private async Task CopyCoreAsync(ItemSelection selection)
    {
        if (Document is not { } document)
        {
            return;
        }

        SetClip(await document.CopyItemsAsync(selection.Page, selection.Items), null, selection.Page);
    }

    private void SetClip(PdfClip clip, PdfPicture? picture, int page)
    {
        _clip = clip;
        _clipPicture = picture;
        _clipPage = page;
        _placed = null;
        _pastes.Clear();
        HasClip = true;
        if (clip.Text.Length > 0)
        {
            SystemClipboard.SetText(clip.Text);
        }

        _clipboardVersion = SystemClipboard.Version;
        _shared = new SharedClip(_clipOwner, picture, clip.Text.Length > 0, _clipboardVersion);
    }

    /// <summary>Xoá các mục đang chọn (F06). false là không có mục nào được chọn.</summary>
    public bool DeleteSelection()
    {
        if (Picked is not null)
        {
            Toast.Info("Chữ này nằm trong ảnh scan", "Bấm chuột phải rồi chọn “Sửa chữ”; xoá hết chữ trong ô gõ là che đi.");
            return true; // không thì phím Delete xoá cả trang
        }

        if (Selection is not { } selection || !CanEdit)
        {
            return false;
        }

        RunBusyAsync(() => DeleteCoreAsync(selection), "Không xoá được").FireAndForget();
        return true;
    }

    [RelayCommand]
    private void DeleteItems() => DeleteSelection();

    private async Task<bool> DeleteCoreAsync(ItemSelection selection)
    {
        if (Document is not { } document)
        {
            return false;
        }

        if (!await document.DeleteItemsAsync(selection.Page, selection.Items))
        {
            ExplainUnsafe();
            return false;
        }

        AfterEdit(document, null);
        return true;
    }

    private void ExplainUnsafe() =>
        Toast.Warning("Không sửa được trang này", "Trang có nội dung mà phần mềm chưa ghi lại đúng được nếu sửa. Trang được giữ nguyên.");

    /// <summary>Kéo tới chỗ mới hoặc đổi cỡ.</summary>
    public Task TransformAsync(ItemSelection selection, PdfRect to) => !CanEdit ? Task.CompletedTask : RunBusyAsync(async () =>
    {
        if (Document is not { } document)
        {
            return;
        }

        var from = selection.Bounds;
        if (!await document.TransformItemsAsync(selection.Page, selection.Items, from, to))
        {
            ExplainUnsafe();
            return;
        }

        AfterEdit(document, null);
        var (sx, sy) = (to.Width / from.Width, to.Height / from.Height);
        Selection = selection with
        {
            Items = [.. selection.Items.Select(i => i with { Bounds = new PdfRect(to.X + (i.Bounds.X - from.X) * sx, to.Y + (i.Bounds.Y - from.Y) * sy, i.Bounds.Width * sx, i.Bounds.Height * sy) })],
        };
        if (selection.Pasted)
        {
            _placed = to;
        }
    }, "Không sửa được");

    [RelayCommand]
    private async Task PasteAsync()
    {
        if (IsBusy || !CanEdit || !await CommitTextAsync())
        {
            return;
        }

        await RunBusyAsync(async () =>
        {
            // Vừa chép thứ khác ở Word, trình duyệt… thì dán chữ đó; không thì dán nội dung đã chép trong phần mềm.
            if (!HasClip && _shared is { HasText: false, Picture: null } other && other.Owner != _clipOwner && other.Version == SystemClipboard.Version)
            {
                Toast.Info("Chưa dán được sang file này", "Hình đã sao chép chỉ dán được trong file của nó. Dùng “Chụp vùng” để lấy hình sang file khác.");
                return;
            }

            var foreign = !HasClip || SystemClipboard.Version != _clipboardVersion;
            var text = foreign ? await SystemClipboard.GetTextAsync() : null;
            if (text is not null && !(HasClip && _clip is { Text.Length: > 0 } own && own.Text.ReplaceLineEndings("\n") == text.ReplaceLineEndings("\n")))
            {
                await PasteTextAsync(text);
            }
            else if (foreign && text is null && await SystemClipboard.GetPictureAsync() is { } picture)
            {
                await PlacePictureAsync(picture);
            }
            else if (await ClipAsync() is { } clip)
            {
                await PasteClipAsync(clip);
            }
            else
            {
                Toast.Info("Chưa có gì để dán", "Chọn chữ hoặc hình rồi bấm Ctrl+C trước.");
            }
        }, "Không dán được");
    }

    private async Task<PdfClip?> ClipAsync() =>
        _clip ??= _clipPicture is { } picture && Document is { } document ? await document.CopyPictureAsync(CurrentPage, picture) : null;

    private async Task PasteClipAsync(PdfClip clip)
    {
        if (Document is not { } document)
        {
            return;
        }

        var page = CurrentPage;
        var times = _pastes.GetValueOrDefault(page);
        var offset = Nudge * (times + (page == _clipPage ? 1 : 0));
        var size = document.Pages[page];
        var at = clip.Bounds.FitInside(size);
        at = at with { X = Shift(at.X, at.Width, size.Width), Y = Shift(at.Y, at.Height, size.Height) };
        var items = await document.PasteAsync([page], clip, at);
        if (items is null)
        {
            ExplainUnsafe();
            return;
        }

        _pastes[page] = times + 1;
        Tool = EditorTool.Select;
        AfterEdit(document, null);
        Selection = new ItemSelection(page, items, Pasted: true);
        _placed = Selection.Bounds;

        // Sát mép phải hoặc mép dưới thì lệch về phía ngược lại, để không trùng khít lên bản trước.
        double Shift(double from, double length, double whole) => from + offset + length <= whole ? from + offset : Math.Max(0, from - offset);
    }

    // Chữ chép từ chương trình khác: dán chữ thường, theo kiểu chữ đang chọn, ở chỗ vừa bấm chuột.
    private async Task PasteTextAsync(string text)
    {
        if (Document is not { } document)
        {
            return;
        }

        var page = CurrentPage;
        var size = document.Pages[page];
        var known = (await document.ReadItemsAsync(page)).SelectMany(i => i.Objects).DefaultIfEmpty(-1).Max();
        var (x, y) = _lastPress is { } press && press.Page == page ? (press.X, press.Y) : (Math.Min(72, size.Width / 8), Math.Min(72, size.Height / 8));
        var baseline = Math.Max(y, _newTextStyle.Size);
        text = text.Trim('\r', '\n');
        for (var attempt = 0; ; attempt++)
        {
            var result = await document.AddTextAsync(page, x, baseline, text, _newTextStyle, PdfTextFit.Wrap);
            if (result.Status != PdfTextStatus.Success)
            {
                if (result.Status == PdfTextStatus.MissingGlyph)
                {
                    Toast.Error("Có ký tự không dùng được", $"Không font nào có ký tự “{result.Detail}”.");
                }
                else if (result.Status == PdfTextStatus.Overflow)
                {
                    Toast.Warning("Không đủ chỗ", "Bấm vào chỗ khác trên trang, cách lề phải xa hơn, rồi dán lại.");
                }
                else if (result.Status != PdfTextStatus.Unchanged)
                {
                    ExplainUnsafe();
                }

                return;
            }

            var items = (await document.ReadItemsAsync(page)).Where(i => i.Objects.All(o => o > known)).ToList();
            var over = items.Count == 0 ? 0 : items.Max(i => i.Bounds.Bottom) - size.Height;
            if (over <= 0)
            {
                Tool = EditorTool.Select;
                AfterEdit(document, null);
                Selection = items.Count == 0 ? null : new ItemSelection(page, items);
                return;
            }

            // Luôn nằm trong trang (BR07): tràn đáy thì dán lại ở cao hơn.
            await document.UndoAsync();
            baseline -= over + 1;
            if (attempt > 0 || baseline < _newTextStyle.Size)
            {
                AfterEdit(document, null);
                Toast.Warning("Đoạn chữ quá dài", "Đoạn chữ không nằm vừa một trang. Hãy chép từng phần.");
                return;
            }
        }
    }

    /// <summary>Dán vào nhiều trang, cùng một vị trí (UC04).</summary>
    [RelayCommand]
    private async Task PasteManyAsync()
    {
        if (IsBusy || !CanEdit || !await CommitTextAsync())
        {
            return;
        }

        await RunBusyAsync(async () =>
        {
            if (Document is not { } document || await ClipAsync() is not { } clip)
            {
                Toast.Info("Chưa có gì để dán", "Chọn chữ, hình hoặc chữ ký rồi sao chép trước.");
                return;
            }

            if (await PasteManyDialog.ShowAsync(document.Pages.Count) is not { } pages)
            {
                return;
            }

            if (await document.PasteAsync(pages, clip, _placed ?? clip.Bounds) is null)
            {
                Toast.Warning("Không dán được", "Có trang mà phần mềm chưa ghi lại đúng được nếu sửa. Không trang nào bị thay đổi.");
                return;
            }

            AfterEdit(document, null);
            Toast.Success($"Đã dán vào {pages.Count} trang", "Bấm Ctrl+Z để bỏ ở tất cả các trang này.");
        }, "Không dán được");
    }

    /// <summary>Nhắc một lần rằng chữ ký, dấu ở đây chỉ là hình ảnh.</summary>
    private async Task<bool> AgreeSignatureNoticeAsync()
    {
        if (Preferences.Default.Get(SignatureNoticeKey, false))
        {
            return true;
        }

        if (!await AppNavigator.ConfirmAsync("Chữ ký, dấu chỉ là hình ảnh",
            "Chữ ký hoặc dấu đặt vào trang ở đây chỉ là hình ảnh, không có giá trị như chữ ký số. Bạn chịu trách nhiệm về quyền sử dụng chữ ký, con dấu đó.", "Tôi đã hiểu", kind: MessageKind.Signature))
        {
            return false;
        }

        Preferences.Default.Set(SignatureNoticeKey, true);
        return true;
    }

    /// <summary>Vừa kéo khung quanh chữ ký hoặc dấu: xem trước, tách nền, sao chép (UC04).</summary>
    public async Task PickSignatureAsync(int page, PdfRect area)
    {
        if (IsBusy || !await EnsureCanCopyAsync())
        {
            return;
        }

        await RunBusyAsync(async () =>
        {
            if (Document is not { } document)
            {
                return;
            }

            if (!await AgreeSignatureNoticeAsync())
            {
                return;
            }

            var picture = await document.CaptureAsync(page, area);
            if (await SignatureDialog.ShowAsync(picture) is not { } result)
            {
                return;
            }

            SetClip(await document.CopyPictureAsync(page, result), result, page);
            Tool = EditorTool.Select;
            Toast.Success("Đã sao chép", "Chuyển tới trang cần đặt rồi bấm “Dán” (Ctrl+V).");
        }, "Không lấy được hình");
    }
}
