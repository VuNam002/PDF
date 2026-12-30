using PdfTricc.Application.Common.Interfaces;
using PdfTricc.Application.Common.Models;

namespace PdfTricc.Features.Editor.Pages;

/// <summary>Tìm và thay thế trong cả file (Ctrl+F, Ctrl+H).</summary>
public sealed partial class EditorPageViewModel
{
    // Bật tắt bộ lọc nào thì lần sau mở ô tìm vẫn vậy; lần đầu thì phân biệt chữ hoa, chữ thường.
    private const string MatchCaseKey = "find.matchCase";
    private const string WholeWordKey = "find.wholeWord";
    private const string IgnoreAccentsKey = "find.ignoreAccents";

    private CancellationTokenSource? _finding;
    private (int Page, int Line, int Start)? _findFrom; // sau khi thay thì đi tiếp từ đây

    [ObservableProperty]
    private bool _isFinding;

    [ObservableProperty]
    private bool _isReplacing;

    [ObservableProperty]
    private string _findText = string.Empty;

    [ObservableProperty]
    private string _replaceText = string.Empty;

    [ObservableProperty]
    private bool _matchCase = Preferences.Default.Get(MatchCaseKey, true);

    [ObservableProperty]
    private bool _wholeWord = Preferences.Default.Get(WholeWordKey, false);

    [ObservableProperty]
    private bool _ignoreAccents = Preferences.Default.Get(IgnoreAccentsKey, false);

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasMatches))]
    [NotifyPropertyChangedFor(nameof(CanReplace))]
    [NotifyPropertyChangedFor(nameof(CanReplaceAll))]
    [NotifyPropertyChangedFor(nameof(FindStatus))]
    private IReadOnlyList<PdfTextMatch> _matches = [];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(FindStatus))]
    private int _matchIndex = -1;

    public bool HasMatches => Matches.Count > 0;

    public bool CanReplace => CanEdit && HasMatches;

    public bool CanReplaceAll => CanReplace && !IsReadingScans && !IsNearFind; // đọc xong ảnh scan mới biết đủ các chỗ; chỗ gần giống có thể là tên người khác

    public string FindStatus => FindText.Length == 0 ? string.Empty : HasMatches ? $"{MatchIndex + 1}/{Matches.Count}{(IsReadingScans ? "+" : string.Empty)}" : IsReadingScans ? "Đang tìm…" : "Không thấy";

    /// <summary>Không có chỗ nào khớp hẳn, đang hiện các chỗ chỉ khác dấu hoặc khác hoa thường.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanReplaceAll))]
    [NotifyPropertyChangedFor(nameof(NearText))]
    private bool _isNearFind;

    /// <summary>Số chỗ gần giống (khác dấu) hiện thêm bên cạnh các chỗ khớp.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(NearText))]
    private int _nearCount;

    public string NearText => IsNearFind ? "Không có chữ khớp hẳn, đây là các chỗ gần giống (thay từng chỗ một)."
        : NearCount > 0 ? $"Trong đó {NearCount} chỗ tô xanh chỉ gần giống (khác dấu); “Thay tất cả” sẽ bỏ qua." : string.Empty;

    // Một từ, hoặc cụm quá ngắn, thì bỏ dấu là ra vô số chữ khác nghĩa.
    private bool HasNear => FindText.Trim() is { Length: >= 6 } text && text.Contains(' ');

    private PdfFind AccentQuery => new(FindText, MatchCase, WholeWord, true);

    private PdfFind Query => IsNearFind ? NearQuery : new(FindText, MatchCase, WholeWord, IgnoreAccents);

    private PdfFind NearQuery => new(FindText, false, WholeWord, true);

    partial void OnFindTextChanged(string value) => FindAsync(show: true).FireAndForget();

    partial void OnMatchCaseChanged(bool value) => Filter(MatchCaseKey, value);

    partial void OnWholeWordChanged(bool value) => Filter(WholeWordKey, value);

    partial void OnIgnoreAccentsChanged(bool value) => Filter(IgnoreAccentsKey, value);

    private void Filter(string key, bool on)
    {
        Preferences.Default.Set(key, on);
        FindAsync(show: true).FireAndForget();
    }

    [RelayCommand]
    private async Task OpenFindAsync(string? mode)
    {
        if (Document is not null && await CommitTextAsync())
        {
            IsReplacing = mode == "replace" && CanEdit;
            IsFinding = true;
            await FindAsync(show: false);
        }
    }

    [RelayCommand]
    private void CloseFind()
    {
        _finding?.Cancel();
        _scanning?.Cancel();
        _showFound = false;
        IsFinding = false;
        MatchIndex = -1;
        Matches = [];
    }

    private async Task FindAsync(bool show)
    {
        _finding?.Cancel();
        var cancel = _finding = new CancellationTokenSource();
        _showFound |= show;
        if (!IsFinding || Document is not { } document || FindText.Length == 0)
        {
            MatchIndex = -1;
            Matches = [];
            (IsNearFind, NearCount) = (false, 0);
            OnPropertyChanged(nameof(FindStatus));
            return;
        }

        try
        {
            await Task.Delay(show ? 250 : 1, cancel.Token); // chờ gõ xong
            var scans = ScansOf(document);
            var found = new List<PdfTextMatch>();
            var near = false;
            var exact = new PdfFind(FindText, MatchCase, WholeWord, IgnoreAccents);
            foreach (var query in new[] { exact, NearQuery })
            {
                if (query != exact && (found.Count > 0 || !scans.IsStarted || IsReadingScans))
                {
                    break; // đọc hết rồi vẫn không có thì mới tìm chữ gần giống
                }

                near = query != exact;
                for (var i = 0; i < document.Pages.Count; i++)
                {
                    var real = await document.FindTextAsync(i, query);
                    List<PdfTextMatch> all = scans.Add(i, query, real);
                    if (all.Exists(m => m.IsHidden) && await document.ReadCoversAsync(i) is { Count: > 0 } covers)
                    {
                        all.RemoveAll(m => m.IsHidden && covers.Any(c => m.Parts.Any(p => c.Contains(p.X + p.Width / 2, p.Y + p.Height / 2)))); // đã che thì không còn thấy
                    }

                    found.AddRange(all);
                    if (cancel.IsCancellationRequested || !ReferenceEquals(Document, document))
                    {
                        return;
                    }
                }
            }

            IsNearFind = near && found.Count > 0;
            NearCount = 0;
            if (!near && found.Count > 0 && scans.IsStarted && !IsReadingScans && !IgnoreAccents && HasNear)
            {
                // Máy đọc ảnh hay sai dấu (PHẦN thành PHÀN): đưa thêm các chỗ đó, đánh dấu riêng để không thay nhầm.
                for (var i = 0; i < document.Pages.Count; i++)
                {
                    if (scans.LinesOf(i) is null)
                    {
                        continue;
                    }

                    var known = found.Where(m => m.Page == i).ToList();
                    var more = scans.Add(i, AccentQuery, []).Where(m => !known.Exists(k => k.Parts.Any(a => m.Parts.Any(b => ScanPages.Overlaps(a, b))))).ToList();
                    if (more.Count > 0)
                    {
                        var (covers, real) = (await document.ReadCoversAsync(i), (await document.ReadTextAsync(i)).Lines);
                        var extra = more.Where(m => (m.Bounds.X + m.Bounds.Width / 2, m.Bounds.Y + m.Bounds.Height / 2) is var (x, y) && !covers.Any(c => c.Contains(x, y)) && !real.Any(l => l.Contains(x, y))).Select(m => m with { IsNear = true }).ToList();
                        found.AddRange(extra);
                        NearCount += extra.Count;
                    }

                    if (cancel.IsCancellationRequested || !ReferenceEquals(Document, document))
                    {
                        return;
                    }
                }

                found = [.. found.OrderBy(m => m.Page)];
            }

            var from = _findFrom ?? (CurrentPage, 0, 0);
            _findFrom = null;
            var kept = !_showFound && MatchIndex >= 0 && MatchIndex < Matches.Count ? found.FindIndex(m => m.Page == Matches[MatchIndex].Page && ScanPages.Overlaps(m.Bounds, Matches[MatchIndex].Bounds)) : -1;
            var index = kept >= 0 ? kept : found.FindIndex(m => (m.Page, m.LineId, m.Start).CompareTo(from) >= 0);
            if (kept < 0)
            {
                MatchIndex = -1; // còn chỗ cũ thì giữ nguyên, không kéo trang đi khi có thêm kết quả
            }

            Matches = found;
            index = found.Count == 0 ? -1 : Math.Max(0, index);
            if (_showFound && index >= 0)
            {
                CurrentPage = found[index].Page; // tới trang trước, rồi mới kéo đúng chỗ vào tầm nhìn
            }

            MatchIndex = index;
            _showFound &= index < 0; // chưa thấy thì chờ đọc thêm trang scan rồi mới nhảy tới

            OnPropertyChanged(nameof(FindStatus));
            if (!scans.IsStarted)
            {
                ReadScansAsync(document, scans).FireAndForget();
            }
        }
        catch (OperationCanceledException)
        {
        }
        catch (ObjectDisposedException)
        {
            // File vừa được đóng để mở file khác.
        }
        catch (Exception ex)
        {
            Log.Error(ex, "Tìm chữ không được");
        }
    }

    [RelayCommand]
    private void NextMatch() => Step(1);

    [RelayCommand]
    private void PreviousMatch() => Step(-1);

    private void Step(int by)
    {
        if (HasMatches)
        {
            var next = (MatchIndex + by + Matches.Count) % Matches.Count;
            CurrentPage = Matches[next].Page; // cuộn tới trang trước, rồi lớp phủ kéo đúng chỗ vào tầm nhìn
            MatchIndex = -1;
            MatchIndex = next;
        }
    }

    [RelayCommand]
    private Task ReplaceOneAsync()
    {
        if (!CanReplace || MatchIndex < 0 || MatchIndex >= Matches.Count)
        {
            return Task.CompletedTask;
        }

        var match = Matches[MatchIndex];
        return match.IsHidden ? RetypeScansAsync([match]) : ReplaceAsync([match], (match.Page, match.LineId, match.Start + ReplaceText.Length), all: false);
    }

    [RelayCommand]
    private Task ReplaceAllAsync()
    {
        if (!CanReplaceAll)
        {
            return Task.CompletedTask;
        }

        var whole = Matches.Where(m => !m.IsNear).ToList();
        return whole.Count == 0 ? Task.CompletedTask : whole.Exists(m => m.IsHidden) ? RetypeScansAsync(whole) : ReplaceAsync(whole, null, all: true);
    }

    private void ExplainBroken(int count)
    {
        if (count > 0)
        {
            Toast.Warning($"{count} chỗ nằm trên nhiều dòng chưa thay được", "Hãy tìm và thay chữ của từng dòng một.");
        }
    }

    private Task ReplaceAsync(IReadOnlyList<PdfTextMatch> matches, (int, int, int)? then, bool all) => RunBusyAsync(async () =>
    {
        if (Document is not { } document)
        {
            return;
        }

        var (texts, broken) = await RewordAsync(document, matches, Query, ReplaceText);
        var result = await document.RewriteTextAsync([.. matches.Select(m => m.Page).Distinct()], null, (p, l) => texts.TryGetValue((p, l.Id), out var text) ? new PdfTextRewrite(text, PdfTextChange.None) : null, PdfTextFit.Shrink);
        ExplainFailed(result);
        ExplainBroken(broken);
        if (result.Changed > 0)
        {
            _findFrom = then;
            AfterEdit(document, null); // nội dung đổi thì tự tìm lại
            if (all && result.Failed == 0)
            {
                Toast.Success($"Đã thay {matches.Count - broken} chỗ", "Bấm Ctrl+Z để bỏ tất cả.");
            }
        }
        else if (result.Failed == 0 && broken == 0)
        {
            Step(1);
        }
    }, "Không thay được");
}
