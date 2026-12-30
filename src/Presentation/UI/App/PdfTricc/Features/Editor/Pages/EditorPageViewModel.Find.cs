using PdfTricc.Application.Common.Interfaces;
using PdfTricc.Application.Common.Models;

namespace PdfTricc.Features.Editor.Pages;

/// <summary>Tìm và thay thế trong cả file (Ctrl+F, Ctrl+H).</summary>
public sealed partial class EditorPageViewModel
{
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
    private bool _matchCase;

    [ObservableProperty]
    private bool _wholeWord;

    [ObservableProperty]
    private bool _ignoreAccents;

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

    public bool CanReplaceAll => CanReplace && !IsReadingScans; // đọc xong ảnh scan mới biết đủ các chỗ

    public string FindStatus => FindText.Length == 0 ? string.Empty : HasMatches ? $"{MatchIndex + 1}/{Matches.Count}{(IsReadingScans ? "+" : string.Empty)}" : IsReadingScans ? "Đang tìm…" : "Không thấy";

    private PdfFind Query => new(FindText, MatchCase, WholeWord, IgnoreAccents);

    partial void OnFindTextChanged(string value) => FindAsync(show: true).FireAndForget();

    partial void OnMatchCaseChanged(bool value) => FindAsync(show: true).FireAndForget();

    partial void OnWholeWordChanged(bool value) => FindAsync(show: true).FireAndForget();

    partial void OnIgnoreAccentsChanged(bool value) => FindAsync(show: true).FireAndForget();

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
            OnPropertyChanged(nameof(FindStatus));
            return;
        }

        try
        {
            await Task.Delay(show ? 250 : 1, cancel.Token); // chờ gõ xong
            var (query, scans) = (Query, ScansOf(document));
            var found = new List<PdfTextMatch>();
            for (var i = 0; i < document.Pages.Count; i++)
            {
                var real = await document.FindTextAsync(i, query);
                List<PdfTextMatch> all = scans.Add(i, query, real);
                if (all.Exists(m => m.IsHidden) && await document.ReadCoversAsync(i) is { Count: > 0 } covers)
                {
                    all.RemoveAll(m => m.IsHidden && covers.Any(c => c.Contains(m.Bounds.X + m.Bounds.Width / 2, m.Bounds.Y + m.Bounds.Height / 2))); // đã che thì không còn thấy
                }

                found.AddRange(all);
                if (cancel.IsCancellationRequested || !ReferenceEquals(Document, document))
                {
                    return;
                }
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

        var (match, query, by) = (Matches[MatchIndex], Query, ReplaceText);
        if (match.IsHidden)
        {
            return RetypeScansAsync([match]);
        }

        return ReplaceAsync([match.Page], (_, l) => l.Id == match.LineId ? new PdfTextRewrite(query.Replace(l.Text, by, match.Start), PdfTextChange.None) : null,
            (match.Page, match.LineId, match.Start + by.Length), all: false);
    }

    [RelayCommand]
    private Task ReplaceAllAsync()
    {
        if (!CanReplaceAll)
        {
            return Task.CompletedTask;
        }

        if (Matches.Any(m => m.IsHidden))
        {
            return RetypeScansAsync([.. Matches]);
        }

        var (query, by) = (Query, ReplaceText);
        return ReplaceAsync([.. Matches.Where(m => !m.IsHidden).Select(m => m.Page).Distinct()], (_, l) => query.In(l.Text).Any() ? new PdfTextRewrite(query.Replace(l.Text, by), PdfTextChange.None) : null, null, all: true);
    }

    private Task ReplaceAsync(IReadOnlyList<int> pages, Func<int, PdfTextLine, PdfTextRewrite?> rewrite, (int, int, int)? then, bool all) => RunBusyAsync(async () =>
    {
        if (Document is not { } document)
        {
            return;
        }

        var count = Matches.Count(m => !m.IsHidden);
        var result = await document.RewriteTextAsync(pages, null, rewrite, PdfTextFit.Shrink);
        ExplainFailed(result);
        if (result.Changed > 0)
        {
            _findFrom = then;
            AfterEdit(document, null); // nội dung đổi thì tự tìm lại
            if (all && result.Failed == 0)
            {
                Toast.Success($"Đã thay {count} chỗ", "Bấm Ctrl+Z để bỏ tất cả.");
            }
        }
        else if (result.Failed == 0)
        {
            Step(1);
        }
    }, "Không thay được");
}
