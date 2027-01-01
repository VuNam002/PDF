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

    /// <summary>Chưa tìm hết các trang.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanReplaceAll))]
    [NotifyPropertyChangedFor(nameof(FindStatus))]
    private bool _isSearching;

    public bool HasMatches => Matches.Count > 0;

    public bool CanReplace => CanEdit && Matches.Any(IsReplaceable);

    public bool CanReplaceAll => CanReplace && !IsSearching;

    // Chữ trong ảnh scan và cụm từ nằm trên nhiều dòng thì tìm được nhưng không thay được.
    private static bool IsReplaceable(PdfTextMatch match) => !match.IsHidden && !match.IsWrapped;

    public string FindStatus => FindText.Length == 0 ? string.Empty : HasMatches ? $"{MatchIndex + 1}/{Matches.Count}{(IsSearching ? "+" : string.Empty)}" : IsSearching ? "Đang tìm…" : "Không thấy";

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
        IsFinding = IsSearching = false;
        MatchIndex = -1;
        Matches = [];
    }

    private async Task FindAsync(bool show)
    {
        _finding?.Cancel();
        var cancel = _finding = new CancellationTokenSource();
        if (!IsFinding || Document is not { } document || FindText.Length == 0)
        {
            MatchIndex = -1;
            Matches = [];
            IsSearching = false;
            OnPropertyChanged(nameof(FindStatus));
            return;
        }

        try
        {
            await Task.Delay(show ? 250 : 1, cancel.Token); // chờ gõ xong
            var (query, count) = (Query, document.Pages.Count);
            var from = _findFrom ?? (CurrentPage, 0, 0);
            _findFrom = null;
            var found = new List<PdfTextMatch>();
            var shownAt = 0L;
            (MatchIndex, Matches, IsSearching) = (-1, [], true);

            // Tìm từ trang đang xem tới cuối rồi vòng lại đầu, có chỗ nào hiện chỗ đó: file vài trăm trang phải mất mấy giây mới tìm hết.
            for (var n = 0; n < count; n++)
            {
                var page = (from.Item1 + n) % count;
                var here = (await document.FindTextAsync(page, query)).ToList();
                if (here.Exists(m => m.IsHidden) && await document.ReadCoversAsync(page) is { Count: > 0 } covers)
                {
                    here.RemoveAll(m => m.IsHidden && m.Parts.Any(p => covers.Any(c => c.Contains(p.X + p.Width / 2, p.Y + p.Height / 2)))); // đã che thì không còn thấy
                }

                if (cancel.IsCancellationRequested || !ReferenceEquals(Document, document))
                {
                    return;
                }

                found.AddRange(here);
                var isLast = n == count - 1;
                if (isLast || (here.Count > 0 && Environment.TickCount64 - shownAt > 400))
                {
                    Show(isLast);
                    shownAt = Environment.TickCount64;
                }
            }

            void Show(bool isLast)
            {
                var current = MatchIndex >= 0 && MatchIndex < Matches.Count ? Matches[MatchIndex] : null; // có thể người dùng đã bấm sang chỗ khác
                var sorted = found.OrderBy(m => (m.Page, m.LineId, m.Start)).ToList();
                var index = current is not null ? sorted.IndexOf(current) : sorted.FindIndex(m => (m.Page, m.LineId, m.Start).CompareTo(from) >= 0);
                if (index < 0 && (isLast || sorted.Exists(m => m.Page < from.Item1)))
                {
                    index = sorted.Count == 0 ? -1 : 0;
                }

                Matches = sorted;
                if (current is null && show && index >= 0)
                {
                    CurrentPage = sorted[index].Page; // tới trang trước, rồi mới kéo đúng chỗ vào tầm nhìn
                }

                MatchIndex = index;
            }

            OnPropertyChanged(nameof(FindStatus));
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
        finally
        {
            if (ReferenceEquals(_finding, cancel))
            {
                IsSearching = false; // bị lần tìm mới thay thì để lần đó lo
            }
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
        if (!IsReplaceable(match))
        {
            Toast.Info("Không thay được chỗ này", match.IsHidden ? "Chữ này nằm trong ảnh scan. Hãy dùng “Che và gõ đè”." : "Cụm từ nằm trên hai dòng. Hãy tìm và thay chữ của từng dòng.");
            return Task.CompletedTask;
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

        var (query, by) = (Query, ReplaceText);
        return ReplaceAsync([.. Matches.Where(IsReplaceable).Select(m => m.Page).Distinct()], (_, l) => query.In(l.Text).Any() ? new PdfTextRewrite(query.Replace(l.Text, by), PdfTextChange.None) : null, null, all: true);
    }

    private Task ReplaceAsync(IReadOnlyList<int> pages, Func<int, PdfTextLine, PdfTextRewrite?> rewrite, (int, int, int)? then, bool all) => RunBusyAsync(async () =>
    {
        if (Document is not { } document)
        {
            return;
        }

        var count = Matches.Count(IsReplaceable);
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
