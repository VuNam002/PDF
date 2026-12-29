using System.Collections.ObjectModel;
using System.Text;
using System.Text.Json;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using PdfTricc.Application.Common.Ai;
using PdfTricc.Features.AiChat.Services;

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

    [ObservableProperty]
    private string _text = text;

    public void Append(string piece) => Text += piece;
}

/// <summary>Một công cụ PDF mà AI gọi được. <see cref="Mutates"/> là có đổi file hay không (phải xác nhận).</summary>
public sealed class ChatToolDef
{
    public required ChatTool Spec { get; init; }

    public bool Mutates { get; init; }

    public required Func<JsonElement, CancellationToken, Task<string>> RunAsync { get; init; }

    /// <summary>Câu mô tả thao tác để hỏi xác nhận; null thì dùng mô tả của công cụ.</summary>
    public Func<JsonElement, string>? Describe { get; init; }
}

/// <summary>Khung chat AI: hỏi đáp và nhờ AI thao tác file PDF đang mở (có xác nhận khi đổi file).</summary>
public sealed partial class ChatViewModel : ObservableObject
{
    private const int MaxRounds = 8;

    private readonly IChatModelFactory _models;
    private readonly Func<CancellationToken, Task<IReadOnlyList<ChatToolDef>>> _tools;
    private readonly Func<CancellationToken, Task<string?>> _describeDocument;
    private readonly Func<string, Task<bool>> _confirm;
    private readonly Action _openSettings;
    private readonly List<ChatMessage> _history = [];
    private CancellationTokenSource? _cancel;

    public ChatViewModel(IChatModelFactory models, Func<CancellationToken, Task<IReadOnlyList<ChatToolDef>>> tools, Func<CancellationToken, Task<string?>> describeDocument, Func<string, Task<bool>> confirm, Action openSettings)
    {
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

    [ObservableProperty]
    private string _input = string.Empty;

    [ObservableProperty]
    private bool _isBusy;

    [ObservableProperty]
    private bool _needsSetup;

    public bool HasMessages => Messages.Count > 0;

    public async Task RefreshReadyAsync() => NeedsSetup = !await AiSettings.IsReadyAsync();

    private void OnSettingsChanged() => RefreshReadyAsync().FireAndForget();

    [RelayCommand]
    private void OpenSettings() => _openSettings();

    [RelayCommand]
    private void Stop() => _cancel?.Cancel();

    [RelayCommand]
    private void Clear()
    {
        if (!IsBusy)
        {
            Messages.Clear();
            _history.Clear();
            OnPropertyChanged(nameof(HasMessages));
        }
    }

    [RelayCommand]
    private async Task SendAsync()
    {
        var text = Input.Trim();
        if (text.Length == 0 || IsBusy)
        {
            return;
        }

        if (await AiSettings.BuildConfigAsync() is not { } config)
        {
            NeedsSetup = true;
            return;
        }

        Input = string.Empty;
        Add(new ChatTurn(ChatTurnKind.User, text));
        _history.Add(new ChatMessage(ChatRole.User, text));

        IsBusy = true;
        _cancel = new CancellationTokenSource();
        try
        {
            var model = _models.Create(config);
            var tools = await _tools(_cancel.Token);
            var specs = tools.Select(t => t.Spec).ToList();
            var system = BuildSystem(await _describeDocument(_cancel.Token));
            await ConverseAsync(model, tools, specs, system, _cancel.Token);
        }
        catch (OperationCanceledException)
        {
            Add(new ChatTurn(ChatTurnKind.Tool, "(đã dừng)"));
        }
        catch (ChatModelException error)
        {
            Add(new ChatTurn(ChatTurnKind.Assistant, "⚠ " + error.Message));
        }
        catch (Exception error)
        {
            Add(new ChatTurn(ChatTurnKind.Assistant, "⚠ Lỗi: " + error.Message));
        }
        finally
        {
            IsBusy = false;
            _cancel = null;
            Scrolled?.Invoke(this, EventArgs.Empty);
        }
    }

    private async Task ConverseAsync(IChatModel model, IReadOnlyList<ChatToolDef> tools, IReadOnlyList<ChatTool> specs, string system, CancellationToken cancel)
    {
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
                    OnPropertyChanged(nameof(HasMessages));
                }

                throw;
            }

            if (reply.Text.Length == 0)
            {
                Messages.Remove(reply); // trợ lý chỉ gọi công cụ, chưa nói gì
                OnPropertyChanged(nameof(HasMessages));
            }

            _history.Add(new ChatMessage(ChatRole.Assistant, said.ToString(), calls.Count > 0 ? calls : null));
            if (calls.Count == 0)
            {
                return;
            }

            var results = new List<ToolResult>();
            foreach (var call in calls)
            {
                results.Add(await RunToolAsync(tools, call, cancel));
            }

            _history.Add(new ChatMessage(ChatRole.User, string.Empty, Results: results));
        }

        Add(new ChatTurn(ChatTurnKind.Tool, "(đã dừng: quá nhiều bước công cụ liên tiếp)"));
    }

    private async Task<ToolResult> RunToolAsync(IReadOnlyList<ChatToolDef> tools, ToolCall call, CancellationToken cancel)
    {
        var tool = tools.FirstOrDefault(t => t.Spec.Name == call.Name);
        var arguments = ParseArguments(call.ArgumentsJson);
        if (tool is null)
        {
            return new ToolResult(call.Id, $"Không có công cụ tên '{call.Name}'.", true);
        }

        var what = tool.Describe?.Invoke(arguments) ?? tool.Spec.Description;
        var note = new ChatTurn(ChatTurnKind.Tool, (tool.Mutates ? "⚙ " : "↳ ") + what + "…");
        Add(note);

        if (tool.Mutates && !await _confirm(what))
        {
            note.Text = "✖ Đã từ chối: " + what;
            return new ToolResult(call.Id, "Người dùng từ chối thao tác này.");
        }

        try
        {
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
        OnPropertyChanged(nameof(HasMessages));
        Scrolled?.Invoke(this, EventArgs.Empty);
    }

    private static string BuildSystem(string? document)
    {
        var builder = new StringBuilder();
        builder.AppendLine("Bạn là trợ lý AI nằm trong phần mềm đọc và sửa PDF tên N_PDF. Trả lời ngắn gọn, rõ ràng bằng tiếng Việt.");
        builder.AppendLine("Bạn có các công cụ để xem và thao tác file PDF đang mở. Hãy dùng công cụ để đọc nội dung thay vì đoán.");
        builder.AppendLine("Khi cần sửa file (nhận dạng chữ, chuyển trang scan thành chữ, xuất Word…), người dùng sẽ được hỏi xác nhận trước; cứ gọi công cụ, đừng tự ý từ chối.");
        builder.AppendLine(string.IsNullOrWhiteSpace(document) ? "Hiện chưa có file PDF nào mở." : "Thông tin file đang mở: " + document);
        return builder.ToString();
    }
}
