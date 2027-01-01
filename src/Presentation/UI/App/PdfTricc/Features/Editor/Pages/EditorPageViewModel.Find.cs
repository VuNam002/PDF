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

    public bool CanReplace => CanEdit && HasMatches;

    public bool CanReplaceAll => CanReplace && !IsSearching;

    /// <summary>Đang thay tới đâu; rỗng là không thay.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(FindStatus))]
    private string _replaceStatus = string.Empty;

    public string FindStatus => ReplaceStatus.Length > 0 ? ReplaceStatus : FindText.Length == 0 ? string.Empty : HasMatches ? $"{MatchIndex + 1}/{Matches.Count}{(IsSearching ? "+" : string.Empty)}" : IsSearching ? "Đang tìm…" : "Không thấy";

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
        _typedFor = (string.Empty, []);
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
    private Task ReplaceOneAsync() => CanReplace && MatchIndex >= 0 && MatchIndex < Matches.Count ? ReplaceAsync([Matches[MatchIndex]]) : Task.CompletedTask;

    [RelayCommand]
    private Task ReplaceAllAsync() => CanReplaceAll ? ReplaceAsync(Matches) : Task.CompletedTask;

    /// <summary>Chữ thật thì sửa thẳng; chữ nằm trong ảnh thì che rồi gõ đè.</summary>
    private Task ReplaceAsync(IReadOnlyList<PdfTextMatch> matches) => RunBusyAsync(async () =>
    {
        if (Document is not { } document)
        {
            return;
        }

        var (query, by, isOne) = (Query, ReplaceText, matches.Count == 1);
        var (hidden, real) = (matches.Where(m => m.IsHidden).ToList(), matches.Where(m => !m.IsHidden).ToList());
        var (done, missed, changed) = (0, 0, false);
        string? problem = null;
        if (hidden.Count > 0)
        {
            _finding?.Cancel();
            var cancel = _finding = new CancellationTokenSource(); // đóng khung tìm là thôi, chưa đổi gì
            try
            {
                var plan = await PlanHiddenCoversAsync(document, hidden, query, by.Trim(), isOne ? null : n => ReplaceStatus = $"Thay {n}/{hidden.Count}", cancel.Token);
                if (!ReferenceEquals(Document, document))
                {
                    return;
                }

                ReplaceStatus = isOne ? string.Empty : "Đang ghi…";
                var results = plan.Count == 0 ? [] : await document.CoverAsync([.. plan.Select(p => p.Cover)]); // mọi chỗ là một bước hoàn tác
                done = plan.Zip(results).SelectMany(p => p.First.Matches.Select(m => (Match: m, Result: p.Second))).GroupBy(p => p.Match).Count(g => g.All(p => Problem(p.Result) is null));
                changed = results.Any(r => r.Status == PdfTextStatus.Success);
                problem = results.Select(Problem).FirstOrDefault(p => p is not null);
                missed = hidden.Count - done;
            }
            catch (OperationCanceledException)
            {
                return;
            }
            finally
            {
                ReplaceStatus = string.Empty;
            }
        }

        if (real.Count > 0)
        {
            var (texts, broken) = await RewordAsync(document, real, query, by);
            var result = await document.RewriteTextAsync([.. real.Select(m => m.Page).Distinct()], null, (p, l) => texts.TryGetValue((p, l.Id), out var text) ? new PdfTextRewrite(text, PdfTextChange.None) : null, PdfTextFit.Shrink);
            ExplainFailed(result);
            changed |= result.Changed > 0;
            done += result.Changed > 0 ? Math.Max(1, real.Count - broken - result.Failed) : 0;
            missed += broken;
        }

        if (changed)
        {
            _findFrom = isOne ? (matches[0].Page, matches[0].LineId, matches[0].Start + (matches[0].IsHidden ? 1 : by.Length)) : null;
            AfterEdit(document, null); // nội dung đổi thì tự tìm lại
            if (!isOne || hidden.Count > 0)
            {
                Toast.Success(isOne ? $"Đã thay ở trang {matches[0].Page + 1}" : $"Đã thay {done} chỗ",
                    hidden.Count > 0 ? "Chữ cũ trong ảnh được che bằng màu giấy rồi gõ đè. Xem lại trang, bấm Ctrl+Z để bỏ." : "Bấm Ctrl+Z để bỏ tất cả.");
            }
        }
        else if (missed == 0)
        {
            Step(1);
        }

        if (missed > 0)
        {
            Toast.Warning($"{missed} chỗ chưa thay được", (problem ?? "Chữ chạy dọc, quá mờ hoặc không rõ nằm tới đâu") + ". Hãy dùng “Che và gõ đè” ở thẻ Trang chủ cho các chỗ này.");
        }
    }, "Không thay được");
}
