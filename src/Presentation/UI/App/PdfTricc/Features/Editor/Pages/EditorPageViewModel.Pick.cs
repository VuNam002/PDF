using PdfTricc.Application.Common.Models;
using PdfTricc.Features.Editor.Services;

namespace PdfTricc.Features.Editor.Pages;

/// <summary>Chữ đang bôi trên một trang scan.</summary>
public sealed record PickedText(int Page, PdfInkPick Pick)
{
    public bool IsAt(int page, double x, double y) => page == Page && Pick.Parts.Any(p => p.Contains(x, y));
}

/// <summary>Bôi chữ trên trang scan như trong trình duyệt: dùng lớp chữ ẩn có sẵn trong file, không nhận dạng lại ảnh.</summary>
public sealed partial class EditorPageViewModel
{
    private const int MaxInks = 12; // trang đã đọc chữ còn giữ lại

    private readonly Dictionary<int, Task<PdfInk>> _inks = [];

    [ObservableProperty]
    private PickedText? _picked;

    /// <summary>Có chữ để tô sáng, gạch chân, gạch ngang.</summary>
    public bool CanMark => CanEdit && (HasSelectedText || Picked is not null);

    partial void OnPickedChanged(PickedText? oldValue, PickedText? newValue)
    {
        if (newValue is not null)
        {
            Selection = null;
        }

        if (oldValue is null != newValue is null)
        {
            OnPropertyChanged(nameof(CanMark));
            OnPropertyChanged(nameof(CanFormat));
            if (newValue is null && Editing is null && Selection is null)
            {
                ShowStyle(_newTextStyle);
            }
        }
    }

    public Task<PdfInk> ReadInkAsync(int page)
    {
        if (Document is not { } document)
        {
            return Task.FromResult(PdfInk.Empty);
        }

        if (_inks.TryGetValue(page, out var known))
        {
            return known;
        }

        if (_inks.Count >= MaxInks)
        {
            _inks.Clear();
        }

        return _inks[page] = document.ReadInkAsync(page);
    }

    /// <summary>Chép chữ đang bôi. false là không có chữ nào đang bôi.</summary>
    private async Task<bool> CopyPickedAsync()
    {
        if (Picked is not { } picked)
        {
            return false;
        }

        if (!IsBusy && await EnsureCanCopyAsync())
        {
            SystemClipboard.SetText(picked.Pick.Text);
        }

        return true;
    }

    /// <summary>Bôi hết chữ của trang đang xem. false là trang không phải bản scan có lớp chữ ẩn.</summary>
    private async Task<bool> PickAllAsync()
    {
        var page = CurrentPage;
        if ((await ReadItemsAsync(page)).Any(i => i.Kind == PdfItemKind.Image) || (await ReadInkAsync(page)).All() is not { } all || page != CurrentPage)
        {
            return false;
        }

        Tool = EditorTool.Select;
        Picked = new PickedText(page, all);
        return true;
    }

    /// <summary>Vệt tô cũ nằm trên phần chữ đang bôi. Bỏ tô thì chạm là tính; đổi màu thì vệt cũ phải nằm quá nửa trong phần bôi.</summary>
    private static bool IsInk(PdfRect old, PdfRect text, bool upright, bool touch)
    {
        var across = Math.Min(old.Right, text.Right) - Math.Max(old.X, text.X);
        var down = Math.Min(old.Bottom, text.Bottom) - Math.Max(old.Y, text.Y);
        var (along, thick, length) = upright ? (down, across, old.Height) : (across, down, old.Width);
        var (one, two) = upright ? (old.Width, text.Width) : (old.Height, text.Height);
        return thick >= 0.6 * Math.Max(one, two) && along > (touch ? 0.5 : 0.5 * length);
    }
}
