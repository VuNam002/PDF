using System.Collections.ObjectModel;
using System.Text;
using System.Text.Json;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using PdfTricc.Application.Common.Ai;
using PdfTricc.Features.AiChat.Services;
using PdfTricc.Features.Editor.Services;
using PdfTricc.UI.Controls;

namespace PdfTricc.Features.AiChat.Pages;

/// <summary>Loại một bong bóng trong khung chat.</summary>
public enum ChatTurnKind
{
    User,
    Assistant,
    Tool,
}

/// <summary>Một bong bóng trong hội thoại. Chữ đổi dần khi câu trả lời chảy về.</summary>
public sealed partial class ChatTurn(ChatTurnKind kind, string text) : ObservableObject
{
    public ChatTurnKind Kind { get; } = kind;

    public bool IsUser => Kind == ChatTurnKind.User;

    public bool IsTool => Kind == ChatTurnKind.Tool;

    public IReadOnlyList<ChatFile> Files { get; init; } = [];

    [ObservableProperty]
    private string _text = text;

    public void Append(string piece) => Text += piece;
}

/// <summary>Một công cụ PDF mà AI gọi được. <see cref="Mutates"/> là có đổi file hay không (phải xác nhận).</summary>
public sealed record ChatToolDef
{
    public required ChatTool Spec { get; init; }

    public bool Mutates { get; init; }

    public required Func<JsonElement, CancellationToken, Task<string>> RunAsync { get; init; }

    /// <summary>Xem trước khi hỏi người dùng: trả về lời nhắn cho AI nếu chưa làm được hoặc cần nói rõ hơn, null là làm được.</summary>
    public Func<JsonElement, CancellationToken, Task<string?>>? CheckAsync { get; init; }

    /// <summary>Câu mô tả thao tác để hỏi xác nhận; null thì dùng mô tả của công cụ.</summary>
    public Func<JsonElement, string>? Describe { get; init; }
}

/// <summary>Khung chat AI: hỏi đáp và nhờ AI thao tác file PDF đang mở (có xác nhận khi đổi file).</summary>
public sealed partial class ChatViewModel : ObservableObject
{
    private const int MaxRounds = 25;
    private const int MaxPast = 60_000; // chữ của hội thoại cũ gửi lại cho AI; dài hơn thì bỏ bớt phần đầu
    private const string Warning = "⚠ ";

    private readonly IChatModelFactory _models;
    private readonly Func<CancellationToken, Task<IReadOnlyList<ChatToolDef>>> _tools;
    private readonly Func<CancellationToken, Task<string?>> _describeDocument;
    private readonly Func<string, Task<bool>> _confirm;
    private readonly Action _openSettings;
    private const int MaxFiles = 8;
    private const string NoWords = "Xem giúp tôi phần đính kèm.";

    private readonly ChatStore _store;
    private readonly ChatFiles _files;
    private readonly Func<string?> _file;
    private readonly List<ChatMessage> _history = [];
    private SavedChat _saved = new();
    private string? _historyModel; // model đã dựng nên _history; null là phải dựng lại từ các bong bóng
    private bool _restored;
    private CancellationTokenSource? _cancel;

    public ChatViewModel(IChatModelFactory models, Func<CancellationToken, Task<IReadOnlyList<ChatToolDef>>> tools, Func<CancellationToken, Task<string?>> describeDocument, Func<string, Task<bool>> confirm, Action openSettings, ChatStore store, ChatFiles files, Func<string?> file)
    {
        _files = files;
        _store = store;
        _file = file;
        _models = models;
        _tools = tools;
        _describeDocument = describeDocument;
        _confirm = confirm;
        _openSettings = openSettings;
        AiSettings.Changed += OnSettingsChanged;
        RefreshReadyAsync().FireAndForget();
    }

    public ObservableCollection<ChatTurn> Messages { get; } = [];

    public event EventHandler? Scrolled;

    /// <summary>File đang chờ gửi kèm câu hỏi tới.</summary>
    public ObservableCollection<ChatFile> Attached { get; } = [];

    [ObservableProperty]
    private bool _isAttaching;

    /// <summary>Đính kèm các file; file nào không đọc được thì báo lý do.</summary>
    public async Task AttachAsync(IReadOnlyList<string> paths)
    {
        if (IsAttaching)
        {
            return;
        }

        IsAttaching = true;
        try
        {
            foreach (var path in paths)
            {
                if (Attached.Count >= MaxFiles)
                {
                    Toaster.Info("Đủ số file rồi", $"Mỗi câu hỏi gửi kèm được tối đa {MaxFiles} file.");
                    return;
                }

                try
                {
                    Attached.Add(await _files.ReadAsync(path));
                }
                catch (ChatModelException error)
                {
                    Toaster.Info("Chưa đính kèm được", error.Message);
                }
            }
        }
        finally
        {
            IsAttaching = false;
        }
    }

    /// <summary>Ctrl+V trong ô chat: dán hình, hoặc các file vừa chép ở Windows Explorer.</summary>
    public async Task PasteAsync()
    {
        var (files, picture) = await SystemClipboard.GetPictureOrFilesAsync();
        if (files.Count > 0)
        {
            await AttachAsync(files);
        }
        else if (picture is not null && Attached.Count < MaxFiles)
        {
            Attached.Add(new ChatFile { Name = $"Ảnh dán {DateTime.Now:HH.mm.ss}.jpg", Pictures = [picture] });
        }
    }

    [ObservableProperty]
    private string _input = string.Empty;

    [ObservableProperty]
    private bool _isBusy;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowsHint))]
    private bool _needsSetup;

    public bool HasMessages => Messages.Count > 0;

    /// <summary>Lời mời hỏi: chỉ hiện khi đã cấu hình AI và chưa có hội thoại.</summary>
    public bool ShowsHint => !NeedsSetup && !HasMessages;

    private void NotifyMessages()
    {
        OnPropertyChanged(nameof(HasMessages));
        OnPropertyChanged(nameof(ShowsHint));
    }

    public async Task RefreshReadyAsync() => NeedsSetup = !await AiSettings.IsReadyAsync();

    private void OnSettingsChanged() => RefreshReadyAsync().FireAndForget();

    [RelayCommand]
    private void OpenSettings() => _openSettings();

    [RelayCommand]
    private void Stop() => _cancel?.Cancel();

    /// <summary>Bắt đầu hội thoại mới; hội thoại đang mở vẫn còn trong lịch sử.</summary>
    [RelayCommand]
    private void New() => Open(new SavedChat());

    /// <summary>Xoá hẳn hội thoại đang mở, có hỏi trước.</summary>
    [RelayCommand]
    private async Task ClearAsync()
    {
        if (!IsBusy && HasMessages && await ShadDialog.ConfirmAsync("Xoá hội thoại?", "Hội thoại đang mở sẽ bị xoá hẳn, không lấy lại được.", "Xoá", "Huỷ") && !IsBusy)
        {
            Delete(_saved);
        }
    }

    public Task<List<SavedChat>> ListSavedAsync() => _store.ListAsync();

    public void Delete(SavedChat chat)
    {
        if (chat.Id == _saved.Id)
        {
            if (IsBusy)
            {
                return; // đang trả lời dở, trả lời xong lại lưu
            }

            Open(new SavedChat());
        }

        _store.Delete(chat.Id);
    }

    /// <summary>Mở một hội thoại để hỏi tiếp.</summary>
    public void Open(SavedChat chat)
    {
        if (IsBusy)
        {
            return;
        }

        _restored = true;
        _saved = chat;
        _historyModel = null;
        Messages.Clear();
        foreach (var turn in chat.Turns)
        {
            Messages.Add(new ChatTurn(turn.Kind, turn.Text) { Files = turn.Files });
        }

        NotifyMessages();
        Scrolled?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>Lần đầu mở khung chat của file: hiện lại hội thoại gần nhất về file đó.</summary>
    public async Task RestoreAsync()
    {
        if (_restored || _file() is not { } file)
        {
            return;
        }

        _restored = true;
        if (await _store.LatestAsync(file) is { } chat && !HasMessages)
        {
            Open(chat);
        }
    }

    private void Save()
    {
        _saved.File = _file() ?? _saved.File;
        _saved.Updated = DateTime.Now;
        _saved.Turns = Messages.Where(turn => turn.Text.Length > 0).Select(turn => new SavedTurn { Kind = turn.Kind, Text = turn.Text, Files = [.. turn.Files] }).ToList();
        _store.Save(_saved);
    }

    /// <summary>
    /// Dựng lại hội thoại cho AI từ các bong bóng, chỉ gồm chữ. Cần khi mở lại hội thoại cũ, khi đổi mô hình (mỗi hãng ghi lời gọi công cụ một kiểu)
    /// và sau khi dừng hoặc lỗi giữa chừng.
    /// </summary>
    private void RebuildHistory()
    {
        _history.Clear();
        foreach (var turn in Messages.Where(t => !t.IsTool && t.Text.Trim().Length > 0 && (t.IsUser || !t.Text.StartsWith(Warning, StringComparison.Ordinal))))
        {
            var role = turn.IsUser ? ChatRole.User : ChatRole.Assistant;
            if (_history.Count > 0 && _history[^1] is var last && last.Role == role)
            {
                _history[^1] = last with { Text = last.Text + "\n\n" + turn.Text, Files = [.. last.Files, .. turn.Files] }; // có hãng bắt hai bên phải nói xen kẽ
            }
            else
            {
                _history.Add(new ChatMessage(role, turn.Text) { Files = turn.Files });
            }
        }

        var length = _history.Sum(message => message.Content.Length);
        while (_history.Count > 1 && (length > MaxPast || _history[0].Role == ChatRole.Assistant))
        {
            length -= _history[0].Content.Length;
            _history.RemoveAt(0);
        }
    }

    [RelayCommand]
    private async Task SendAsync()
    {
        var text = Input.Trim();
        if ((text.Length == 0 && Attached.Count == 0) || IsBusy || IsAttaching)
        {
            return;
        }

        if (await AiSettings.BuildConfigAsync() is not { } config)
        {
            NeedsSetup = true;
            return;
        }

        if (Attached.Any(file => file.Pictures.Count > 0) && !AiSettings.SeesPictures(config.Provider))
        {
            Toaster.Info("Mô hình này chưa xem được hình", "Bấm tên mô hình để đổi sang Claude Code hoặc ChatGPT, rồi gửi lại.");
            return;
        }

        List<ChatFile> files = [.. Attached];
        Attached.Clear();
        text = text.Length == 0 ? NoWords : text;
        Input = string.Empty;
        Add(new ChatTurn(ChatTurnKind.User, text) { Files = files });
        var chosen = $"{config.Provider}/{config.Model}/{config.OAuth}";
        if (_historyModel == chosen)
        {
            _history.Add(new ChatMessage(ChatRole.User, text) { Files = files });
        }
        else
        {
            RebuildHistory();
        }

        _historyModel = null; // chỉ dùng tiếp nếu lượt này xong trọn vẹn
        Save();
        IsBusy = true;
        _cancel = new CancellationTokenSource();
        try
        {
            var model = _models.Create(config);
            var tools = await _tools(_cancel.Token);
            var specs = Specs(tools);
            var system = BuildSystem(await _describeDocument(_cancel.Token));
            await ConverseAsync(model, tools, specs, system, _cancel.Token);
            _historyModel = chosen;
        }
        catch (OperationCanceledException)
        {
            Add(new ChatTurn(ChatTurnKind.Tool, "(đã dừng)"));
        }
        catch (ChatModelException error)
        {
            Add(new ChatTurn(ChatTurnKind.Assistant, Warning + error.Message));
        }
        catch (Exception error)
        {
            Add(new ChatTurn(ChatTurnKind.Assistant, Warning + "Lỗi: " + error.Message));
        }
        finally
        {
            IsBusy = false;
            _cancel = null;
            Save();
            Scrolled?.Invoke(this, EventArgs.Empty);
        }
    }

    /// <summary>Mô tả công cụ gửi cho AI, kèm công cụ nào chỉ xem.</summary>
    internal static List<ChatTool> Specs(IReadOnlyList<ChatToolDef> tools) => tools.Select(t => t.Spec with { ReadOnly = !t.Mutates }).ToList();

    private async Task ConverseAsync(IChatModel model, IReadOnlyList<ChatToolDef> tools, IReadOnlyList<ChatTool> specs, string system, CancellationToken cancel)
    {
        var usedTool = false;
        if (model is IToolCallingModel caller)
        {
            var turn = new SemaphoreSlim(1, 1); // AI có thể gọi vài công cụ cùng lúc: làm lần lượt, hỏi từng câu một
            caller.RunTool = async (call, stop) =>
            {
                await turn.WaitAsync(stop);
                try
                {
                    return await MainThread.InvokeOnMainThreadAsync(() =>
                    {
                        usedTool = true;
                        return RunToolAsync(tools, call, _confirm, Add, stop);
                    });
                }
                finally
                {
                    turn.Release();
                }
            };
        }

        for (var round = 0; round < MaxRounds; round++)
        {
            cancel.ThrowIfCancellationRequested();
            var reply = new ChatTurn(ChatTurnKind.Assistant, string.Empty);
            Add(reply);
            var said = new StringBuilder();
            var calls = new List<ToolCall>();
            try
            {
                await foreach (var piece in model.StreamAsync(system, _history, specs, cancel))
                {
                    if (piece is ChatTextDelta delta)
                    {
                        if (usedTool)
                        {
                            if (reply.Text.Length == 0)
                            {
                                Messages.Remove(reply);
                            }

                            reply = new ChatTurn(ChatTurnKind.Assistant, string.Empty); // nói tiếp sau khi chạy công cụ: bong bóng mới, nằm dưới dòng công cụ
                            Add(reply);
                            said.Append("\n\n");
                        }

                        usedTool = false;
                        reply.Append(delta.Text);
                        said.Append(delta.Text);
                        Scrolled?.Invoke(this, EventArgs.Empty);
                    }
                    else if (piece is ChatToolRequest request)
                    {
                        calls.Add(request.Call);
                    }
                }
            }
            catch
            {
                if (reply.Text.Length == 0)
                {
                    Messages.Remove(reply); // đừng để lại bong bóng trống khi lỗi
                    NotifyMessages();
                }

                throw;
            }

            if (reply.Text.Length == 0)
            {
                Messages.Remove(reply); // trợ lý chỉ gọi công cụ, chưa nói gì
                NotifyMessages();
            }

            _history.Add(new ChatMessage(ChatRole.Assistant, said.ToString(), calls.Count > 0 ? calls : null));
            if (calls.Count == 0)
            {
                return;
            }

            var results = new List<ToolResult>();
            foreach (var call in calls)
            {
                results.Add(await RunToolAsync(tools, call, _confirm, Add, cancel));
            }

            _history.Add(new ChatMessage(ChatRole.User, string.Empty, Results: results));
        }

        Add(new ChatTurn(ChatTurnKind.Tool, "(đã dừng: quá nhiều bước công cụ liên tiếp)"));
    }

    /// <summary>Chạy một công cụ, hỏi trước nếu nó đổi file. <paramref name="show"/> nhận dòng ghi chú để hiện trong hội thoại.</summary>
    internal static async Task<ToolResult> RunToolAsync(IReadOnlyList<ChatToolDef> tools, ToolCall call, Func<string, Task<bool>> confirm, Action<ChatTurn>? show, CancellationToken cancel)
    {
        var tool = tools.FirstOrDefault(t => t.Spec.Name == call.Name);
        var arguments = ParseArguments(call.ArgumentsJson);
        if (tool is null)
        {
            return new ToolResult(call.Id, $"Không có công cụ tên '{call.Name}'.", true);
        }

        var what = tool.Describe?.Invoke(arguments) ?? tool.Spec.Description;
        var note = new ChatTurn(ChatTurnKind.Tool, (tool.Mutates ? "⚙ " : "↳ ") + what + "…");
        show?.Invoke(note);

        try
        {
            if (tool.CheckAsync is { } check && await check(arguments, cancel) is { } reason)
            {
                note.Text = "↳ Xem lại: " + what;
                return new ToolResult(call.Id, reason);
            }

            if (tool.Mutates && !await confirm(what))
            {
                note.Text = "✖ Đã từ chối: " + what;
                return new ToolResult(call.Id, "Người dùng từ chối thao tác này.");
            }

            cancel.ThrowIfCancellationRequested(); // bấm Dừng trong lúc đang hỏi
            var output = await tool.RunAsync(arguments, cancel);
            note.Text = "✓ " + what;
            return new ToolResult(call.Id, string.IsNullOrWhiteSpace(output) ? "Xong." : output);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception error)
        {
            note.Text = "✖ " + what + ": " + error.Message;
            return new ToolResult(call.Id, "Lỗi: " + error.Message, true);
        }
    }

    private static JsonElement ParseArguments(string json)
    {
        try
        {
            if (!string.IsNullOrWhiteSpace(json))
            {
                return JsonDocument.Parse(json).RootElement.Clone();
            }
        }
        catch (JsonException)
        {
            // tham số hỏng: trả về đối tượng rỗng
        }

        return JsonDocument.Parse("{}").RootElement.Clone();
    }

    private void Add(ChatTurn turn)
    {
        Messages.Add(turn);
        NotifyMessages();
        Scrolled?.Invoke(this, EventArgs.Empty);
    }

    private static string BuildSystem(string? document)
    {
        var builder = new StringBuilder();
        builder.AppendLine("Bạn là trợ lý AI nằm trong phần mềm đọc và sửa PDF tên N_PDF. Trả lời ngắn gọn, rõ ràng bằng tiếng Việt.");
        builder.AppendLine($"Hôm nay là {DateTime.Now.ToString("dddd, dd/MM/yyyy", new System.Globalization.CultureInfo("vi-VN"))}.");
        builder.AppendLine("Viết chữ thường, không dùng ký hiệu Markdown như ** hay #, vì khung chat hiện nguyên các ký hiệu đó.");
        builder.AppendLine("Bạn có các công cụ để xem và thao tác file PDF đang mở. Hãy dùng công cụ để đọc nội dung thay vì đoán.");
        builder.AppendLine("Bạn sửa được file: thay chữ, che và gõ đè trên trang scan, thêm chữ, tô sáng, ghi chú, xoay, xoá, chuyển trang, số trang, hình mờ, hoàn tác, lưu… Người dùng bảo làm gì thì gọi công cụ làm luôn việc đó, đừng chỉ hướng dẫn; phần mềm tự hỏi xác nhận trước khi đổi file, nên đừng hỏi lại lần nữa.");
        builder.AppendLine("Đổi chữ trên trang scan thì dùng replace_text kèm số trang. Chỉ làm đúng chỗ người dùng nói; nếu họ không nói rõ chỗ nào mà có nhiều chỗ giống nhau thì hỏi lại. Nếu trong hội thoại trước đó bạn từng nói không sửa được thì lời đó không còn đúng: hãy xem lại các công cụ đang có.");
        builder.AppendLine("Chỉ nói đã làm xong khi công cụ báo xong; công cụ báo lỗi thì nói rõ lý do.");
        builder.AppendLine(string.IsNullOrWhiteSpace(document) ? "Hiện chưa có file PDF nào mở." : "Thông tin file đang mở: " + document);
        return builder.ToString();
    }
}
