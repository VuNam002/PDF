using PdfTricc.Application.Common.Models;
using PdfTricc.Features.Editor.Services;
using PdfTricc.Features.Editor.Views;

namespace PdfTricc.Features.Editor.Pages;

/// <summary>Màn phủ lên vùng xem: đang tắt, ghép thêm file, tách thành nhiều file (<see cref="OrganizeView"/>), hay chuyển sang Word (<see cref="WordView"/>).</summary>
public enum OrganizeMode
{
    None,
    Merge,
    Split,
    Word,
}

/// <summary>Ghép và tách ngay trên lưới các trang của file đang mở (UC05).</summary>
public sealed partial class EditorPageViewModel
{
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsMerging))]
    [NotifyPropertyChangedFor(nameof(IsSplitting))]
    [NotifyPropertyChangedFor(nameof(IsConvertingWord))]
    private OrganizeMode _organize;

    /// <summary>File ghép vào sẽ đứng trước trang ở vị trí này; null là cuối file.</summary>
    [ObservableProperty]
    private int? _insertAt;

    /// <summary>Các chỗ cắt, tăng dần: số 3 là cắt trước trang có chỉ số 3.</summary>
    [ObservableProperty]
    private IReadOnlyList<int> _cuts = [];

    public bool IsMerging => Organize == OrganizeMode.Merge;

    public bool IsSplitting => Organize == OrganizeMode.Split;

    public bool IsConvertingWord => Organize == OrganizeMode.Word;

    /// <summary>Các phần sẽ tách ra, theo chỗ cắt.</summary>
    public IReadOnlyList<(int First, int Count)> Parts
    {
        get
        {
            int[] edges = [0, .. Cuts, Document?.Pages.Count ?? 0];
            return [.. edges.Zip(edges.Skip(1), (from, to) => (from, to - from))];
        }
    }

    /// <summary>Mở màn xếp trang; bấm lại nút đang bật thì đóng.</summary>
    [RelayCommand]
    private async Task StartOrganizeAsync(OrganizeMode mode)
    {
        if (Organize == mode)
        {
            Organize = OrganizeMode.None;
            return;
        }

        if (Document is null || IsBusy || !await licenseDialog.AllowAsync() || !await CommitTextAsync() || (mode == OrganizeMode.Word && !await EnsureCanCopyAsync()))
        {
            return;
        }

        CloseFind();
        Selection = null;
        Tool = EditorTool.Select;
        Organize = mode;
    }

    // Chuyển sang việc khác trên trang thì phải thấy lại trang.
    partial void OnToolChanged(EditorTool value) => LeaveOrganize(value != EditorTool.Select);

    partial void OnIsFindingChanged(bool value) => LeaveOrganize(value);

    // Ở màn xếp trang có thể không chọn trang nào; ra ngoài thì chọn lại trang đang xem.
    partial void OnOrganizeChanged(OrganizeMode value)
    {
        if (value == OrganizeMode.None && !HasSelectedPages)
        {
            SelectedPages = [CurrentPage];
        }
    }

    private void LeaveOrganize(bool leave)
    {
        if (leave)
        {
            Organize = OrganizeMode.None;
        }
    }

    /// <summary>Số trang vừa đổi: bỏ những chỗ cắt, chỗ chèn không còn nữa.</summary>
    private void TrimOrganize()
    {
        var count = Document?.Pages.Count ?? 0;
        Cuts = [.. Cuts.Where(c => c < count)];
        InsertAt = InsertAt < count ? InsertAt : null;
    }

    // ---- Ghép ----

    [RelayCommand]
    private async Task MergeAsync()
    {
        if (CanEdit && !IsBusy && await PdfOpener.PickManyAsync() is { Count: > 0 } paths)
        {
            await MergeFilesAsync(paths);
        }
    }

    /// <summary>Đưa mọi trang của các file vào chỗ đã chọn. Trang thừa thì xoá sau, ngay trên lưới.</summary>
    public async Task MergeFilesAsync(IReadOnlyList<string> picked)
    {
        var paths = picked.Where(p => string.Equals(Path.GetExtension(p), ".pdf", StringComparison.OrdinalIgnoreCase)).ToList();
        if (paths.Count == 0)
        {
            Toast.Warning("Chỉ ghép được file PDF", "Word, Excel, PowerPoint thì chuyển sang PDF ở trang chủ trước.");
            return;
        }

        if (!CanEdit || IsBusy || !await CommitTextAsync())
        {
            return;
        }

        await RunBusyAsync(async () =>
        {
            if (paths.Count > 1)
            {
                if (await MergeFilesDialog.ShowAsync(paths) is not { } ordered)
                {
                    return;
                }

                paths = [.. ordered];
            }

            await InsertFilesAsync(paths);
        }, "Không ghép được file");
    }

    private async Task InsertFilesAsync(IReadOnlyList<string> paths)
    {
        if (Document is not { } document)
        {
            return;
        }

        // So khổ giấy không kể hướng: A4 ngang và A4 dọc là cùng khổ.
        static (int, int) Paper(PdfPageSize s) => ((int)Math.Round(Math.Min(s.Width, s.Height) / 5), (int)Math.Round(Math.Max(s.Width, s.Height) / 5));
        var known = document.Pages.Select(Paper).ToHashSet();
        var (first, atEnd, differs, files) = (InsertAt ?? document.Pages.Count, InsertAt is null, false, 0);
        var position = first;
        foreach (var path in paths)
        {
            if (await opener.OpenForCopyAsync(path) is not { } source)
            {
                continue; // đã báo vì sao không mở được
            }

            await using (source)
            {
                var count = source.Pages.Count;
                differs |= source.Pages.Any(p => !known.Contains(Paper(p)));
                await EditCoreAsync(d => d.InsertPagesAsync(source, [.. Enumerable.Range(0, count)], position), [.. Enumerable.Range(first, position + count - first)]);
                position += count;
                files++;
                InsertAt = atEnd ? null : position; // file ghép sau đứng tiếp sau file này
            }
        }

        if (files > 0)
        {
            Toast.Success($"Đã ghép {position - first} trang từ {(files == 1 ? "1 file" : $"{files} file")}",
                differs ? "Có trang khác khổ giấy với file này. Khổ gốc được giữ nguyên." : "Bấm Ctrl+Z để bỏ. Nhớ lưu file khi xong.");
        }
    }

    // ---- Tách ----

    public void ToggleCut(int position) => Cuts = Cuts.Contains(position) ? [.. Cuts.Where(c => c != position)] : [.. Cuts.Append(position).Order()];

    /// <summary>Cứ <paramref name="pages"/> trang thì cắt một lần; 0 là bỏ hết chỗ cắt.</summary>
    public void CutEvery(int pages)
    {
        var count = Document?.Pages.Count ?? 0;
        Cuts = pages <= 0 ? [] : EvenCuts(count, pages);
    }

    /// <summary>Số trang mỗi file khi đang cắt đều; null là chưa cắt hoặc cắt tuỳ ý.</summary>
    public int? EvenCut => Cuts.Count > 0 && Cuts.SequenceEqual(EvenCuts(Document?.Pages.Count ?? 0, Cuts[0])) ? Cuts[0] : null;

    private static int[] EvenCuts(int count, int pages) => [.. Enumerable.Range(1, Math.Max(0, (count - 1) / pages)).Select(i => i * pages)];

    [RelayCommand]
    private Task SplitAsync() => Cuts.Count == 0 ? Task.CompletedTask
        : ExportAsync(d => exporter.SplitAsync(d, FileName, Parts), "Không tách được file");
}
