using System.Text.Json;
using PdfTricc.Application.Common.Ai;
using PdfTricc.Application.Common.Interfaces;
using PdfTricc.Application.Common.Models;
using PdfTricc.Application.Common.Word.Docx;
using PdfTricc.Features.AiChat.Views;
using PdfTricc.Features.Editor.Services;
using PdfTricc.Features.Editor.Views;
using PdfTricc.Features.Home.Services;
using PdfTricc.Features.WordDocs.Views;
using PdfTricc.UI.Controls;

namespace PdfTricc.Features.WordDocs.Pages;

/// <summary>Vùng soạn thảo mà màn Word điều khiển; xem <see cref="Views.WordEditor"/>.</summary>
internal interface IWordEditor
{
    /// <summary>Chạy một câu lệnh của editor.js, trả về kết quả dạng JSON; "null" là lệnh bị lỗi.</summary>
    Task<string> CallAsync(string script);

    /// <summary>"cut", "copy" hoặc "paste".</summary>
    Task PressAsync(string command);

    /// <summary>Trang đang soạn thành PDF, do chính phần soạn thảo in ra.</summary>
    Task<byte[]> ToPdfAsync();

    void FocusText();

    /// <summary>Tắt hẳn, sau khi tab đã gỡ khỏi cửa sổ.</summary>
    void Shutdown();
}

/// <summary>Con trỏ đang ở chữ kiểu gì, tài liệu dài bao nhiêu… do editor.js báo sau mỗi lần sửa hoặc dời con trỏ.</summary>
public sealed record WordState
{
    public bool Bold { get; init; }
    public bool Italic { get; init; }
    public bool Underline { get; init; }
    public bool Strike { get; init; }
    public string Font { get; init; } = string.Empty;
    public double Size { get; init; }
    public string Raise { get; init; } = string.Empty;
    public string Style { get; init; } = string.Empty;
    public string Align { get; init; } = "left";
    public string List { get; init; } = string.Empty;
    public double Line { get; init; } = 1;
    public bool InTable { get; init; }
    public int Page { get; init; } = 1;
    public int Pages { get; init; } = 1;
    public int Words { get; init; }
    public double Zoom { get; init; } = 1;
    public bool CanUndo { get; init; }
    public bool CanRedo { get; init; }
    public bool HasChosen { get; init; }
    public bool IsPainting { get; init; }
    public bool ShowsHeadings { get; init; }
    public bool ShowsComments { get; init; }

    public bool ShowsErrors { get; init; }

    public bool ShowsGrid { get; init; }
    public bool ShowsMarks { get; init; }
    public bool IsLink { get; init; }

    public static WordState Read(JsonElement m) => new()
    {
        Bold = m.GetProperty("bold").GetBoolean(),
        Italic = m.GetProperty("italic").GetBoolean(),
        Underline = m.GetProperty("underline").GetBoolean(),
        Strike = m.GetProperty("strike").GetBoolean(),
        Font = m.GetProperty("font").GetString() ?? string.Empty,
        Size = m.GetProperty("size").GetDouble(),
        Raise = m.GetProperty("raise").GetString() ?? string.Empty,
        Style = m.GetProperty("style").GetString() ?? string.Empty,
        Align = m.GetProperty("align").GetString() ?? string.Empty,
        List = m.GetProperty("list").GetString() ?? string.Empty,
        Line = m.GetProperty("line").GetDouble(),
        InTable = m.GetProperty("table").GetBoolean(),
        Page = m.GetProperty("page").GetInt32(),
        Pages = m.GetProperty("pages").GetInt32(),
        Words = m.GetProperty("words").GetInt32(),
        Zoom = m.GetProperty("zoom").GetDouble(),
        CanUndo = m.GetProperty("undo").GetBoolean(),
        CanRedo = m.GetProperty("redo").GetBoolean(),
        HasChosen = m.GetProperty("chosen").GetBoolean(),
        IsPainting = m.GetProperty("painting").GetBoolean(),
        ShowsHeadings = m.GetProperty("nav").GetBoolean(),
        ShowsComments = m.GetProperty("talk").GetBoolean(),
        ShowsErrors = m.GetProperty("proof").GetBoolean(),
        ShowsGrid = m.GetProperty("grid").GetBoolean(),
        ShowsMarks = m.GetProperty("marks").GetBoolean(),
        IsLink = m.GetProperty("linked").GetBoolean(),
    };
}

/// <summary>Một tài liệu Word đang soạn. Mỗi tab một bộ riêng, xem <see cref="AppTabs"/>.</summary>
public sealed partial class WordPageViewModel(
    IAppNavigator appNavigator, AppTabs tabs, RecentFiles recent, IPdfEngine engine, ILicenseService license, LicenseDialog licenseDialog, RecoveryStore recovery, IMcpHost mcpHost)
    : BaseViewModel(appNavigator)
{
    private const string Filter = "Tài liệu Word (*.docx)\0*.docx\0";

    private DocxFile? _file;
    private string _newName = "Tài liệu mới";
    private byte[]? _lastSaved; // để mở lại khi phần soạn thảo bị tắt đột ngột
    private DateTime _diskTime; // lúc file được ghi lần cuối mà mình biết
    private string _agreed = string.Empty; // những phần người dùng đã đồng ý bỏ
    private byte[]? _backup; // bản sao lưu gần nhất, mới hơn bản đã lưu
    private bool _isBackup; // nội dung lấy từ bản sao lưu, chưa có trong file nào
    private int _seenVersion;
    private bool _isSaving;
    private bool _isClosed;

    internal IWordEditor? Editor { get; set; }

    [ObservableProperty]
    private WordState _state = new();

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(FileName))]
    [NotifyPropertyChangedFor(nameof(FolderText))]
    private string? _currentPath;

    [ObservableProperty]
    private bool _hasUnsavedChanges;

    public string FileName => CurrentPath is null ? _newName + ".docx" : Path.GetFileName(CurrentPath);

    public string FolderText => CurrentPath is null ? "  –  Chưa lưu" : $"  –  {Path.GetDirectoryName(CurrentPath)}";

    public IReadOnlyList<(string Id, string Label)> Styles => _file?.Styles ?? [];

    public IReadOnlyList<string> Fonts => engine.FontFamilies;

    /// <summary>Gói dữ liệu cho editor.js mở.</summary>
    internal string Content => _file!.ToEditor(Environment.UserName, _isBackup, Fonts);

    // ---- Mở ----

    /// <param name="number">Tài liệu mới thứ mấy đang mở, để tên các tab không trùng nhau.</param>
    public async Task NewFileAsync(int number)
    {
        _newName = number > 1 ? $"Tài liệu mới {number}" : "Tài liệu mới";
        _file = await Task.Run(DocxFile.Create);
        tabs.Show(this);
    }

    /// <summary>false là không mở được, đã báo vì sao.</summary>
    public async Task<bool> OpenFileAsync(string path)
    {
        try
        {
            _diskTime = File.GetLastWriteTimeUtc(path);
            _file = await Task.Run(async () =>
            {
                // Đang mở ở Word thì vẫn đọc được, chỉ không ghi đè được.
                await using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                using var buffer = new MemoryStream();
                await stream.CopyToAsync(buffer);
                return DocxFile.Open(buffer.ToArray());
            });
        }
        catch (DocxException ex)
        {
            Log.Warning(ex, "Không đọc được file Word");
            Toast.Error("Không mở được file Word", ex.Message);
            return false;
        }
        catch (Exception ex)
        {
            Log.Error(ex, "Không mở được file Word");
            Toast.Error("Không mở được file Word", ex is IOException or UnauthorizedAccessException ? "File không còn ở đó, hoặc bạn không có quyền đọc." : ex.Message);
            return false;
        }

        CurrentPath = path;
        recent.Add(path);
        tabs.Show(this);
        if (!license.CanUse)
        {
            Toast.Warning(licenseDialog.Summary, "Chỉ còn xem và xuất PDF. Kích hoạt để lưu được.");
        }

        return true;
    }

    /// <summary>Hỏi có mở lại một bản sao lưu không. false là để sau: ngừng hỏi, giữ nguyên các bản còn lại.</summary>
    public async Task<bool> RecoverAsync(RecoveryStore.Entry entry)
    {
        var answered = false;
        await RunBusyAsync(async () =>
        {
            var answer = await AppNavigator.ChooseAsync("Khôi phục tài liệu đang soạn?",
                $"Lần trước phần mềm bị tắt khi “{Path.GetFileName(entry.OriginalPath)}” chưa được lưu. Bản sửa lúc {entry.Time:HH:mm dd/MM/yyyy} vẫn còn.", "Khôi phục", "Bỏ bản này", "Để sau", MessageKind.Restore);
            if (answer == false)
            {
                RecoveryStore.Delete(entry);
                answered = true;
            }
            else if (answer == true)
            {
                _backup = await File.ReadAllBytesAsync(entry.Backup);
                _file = await Task.Run(() => DocxFile.Open(_backup));
                _isBackup = true;
                if (Path.IsPathRooted(entry.OriginalPath))
                {
                    // File gốc bị ghi sau bản sao lưu: để ngày trống thì lúc lưu sẽ hỏi trước khi đè.
                    CurrentPath = entry.OriginalPath;
                    _diskTime = File.Exists(entry.OriginalPath) && File.GetLastWriteTime(entry.OriginalPath) <= entry.Time ? File.GetLastWriteTimeUtc(entry.OriginalPath) : default;
                }
                else
                {
                    _newName = Path.GetFileNameWithoutExtension(entry.OriginalPath);
                }

                await recovery.AdoptAsync(entry);
                tabs.Show(this);
                answered = true;
            }
        }, "Không khôi phục được");
        return answered;
    }

    /// <summary>Người dùng đã trả lời xong, cửa sổ sắp đóng: không cần bản sao lưu nữa.</summary>
    public Task ForgetBackupAsync() => recovery.ClearAsync();

    // Chạy ngầm sau khi ngừng gõ một lúc. Đang gõ dở một chữ có dấu thì thôi, lần sửa sau ghi.
    private async Task<PdfSaveStatus> BackupAsync(string path)
    {
        var json = Editor is { } editor && !_isSaving ? await editor.CallAsync("word.save(true)") : "null";
        if (json == "null" || _file is not { } file)
        {
            return PdfSaveStatus.FileInUse;
        }

        var content = await Task.Run(() => file.Save(json).Content);
        await File.WriteAllBytesAsync(path, content);
        if (HasUnsavedChanges && !_isSaving) // vừa lưu xong trong lúc này thì bản đã lưu mới hơn
        {
            _backup = content;
        }

        return PdfSaveStatus.Success;
    }

    [RelayCommand]
    private Task OpenAsync() => IsBusy ? Task.CompletedTask : tabs.PickWordAsync();

    [RelayCommand]
    private Task NewAsync() => IsBusy ? Task.CompletedTask : tabs.NewWordAsync();

    // ---- Nghe vùng soạn thảo ----

    internal void OnMessage(JsonElement message)
    {
        switch (message.GetProperty("type").GetString())
        {
            case "state":
                ShowState(message);
                break;
            case "key" when !ShadOverlay.HasDialog || message.GetProperty("name").GetString() == "escape":
                Press(message.GetProperty("name").GetString()!);
                break;
            case "replaced":
                Toast.Success($"Đã thay {message.GetProperty("count").GetInt32()} chỗ");
                break;
            case "error":
                Toast.Warning(message.GetProperty("text").GetString()!);
                break;
            case "info":
                Toast.Info(message.GetProperty("text").GetString()!);
                break;
            case "link":
                OpenLinkAsync(message.GetProperty("url").GetString()).FireAndForget();
                break;
            case "fault":
                Log.Error("Vùng soạn thảo Word báo lỗi: {Text}", message.GetProperty("text").GetString());
                break;
        }
    }

    private void ShowState(JsonElement message)
    {
        State = WordState.Read(message);
        HasUnsavedChanges = message.GetProperty("dirty").GetBoolean();
        var version = message.GetProperty("version").GetInt32();
        if (HasUnsavedChanges && version != _seenVersion)
        {
            recovery.Changed(CurrentPath ?? FileName, ".docx", BackupAsync);
        }
        else if (!HasUnsavedChanges && version != _seenVersion)
        {
            _backup = null; // vừa lưu, hoặc hoàn tác về đúng bản đã lưu
            recovery.ClearAsync().FireAndForget();
        }

        _seenVersion = version;
    }

    private static async Task OpenLinkAsync(string? url)
    {
        if (Uri.TryCreate(url, UriKind.Absolute, out var address) && address.Scheme is "http" or "https" or "mailto" or "tel")
        {
            await Launcher.Default.OpenAsync(address);
        }
    }

    private async Task PastePlainAsync()
    {
        if (await Clipboard.Default.GetTextAsync() is { Length: > 0 } text)
        {
            Run("plain", text);
        }
        else
        {
            Toast.Info("Bảng tạm không có chữ");
        }
    }

    /// <summary>Trợ lý AI đọc hoặc sửa tài liệu, xem hàm assistant của editor.js.</summary>
    /// <exception cref="InvalidOperationException">Không làm được, kèm lý do cho trợ lý.</exception>
    internal async Task<string> AssistAsync(string name, System.Text.Json.Nodes.JsonObject arguments)
    {
        var json = Editor is { } editor ? await editor.CallAsync($"word.ai({JsonSerializer.Serialize(name)}, {arguments.ToJsonString()})") : "null";
        var said = json == "null" ? "!Tài liệu chưa mở xong hoặc đã đóng." : JsonSerializer.Deserialize<string>(json) ?? string.Empty;
        return said is ['!', ..] ? throw new InvalidOperationException(said[1..]) : said;
    }

    // Báo cáo của editor.js đi sau một nhịp vẽ; việc hệ trọng (đóng file) thì hỏi thẳng cho chắc.
    private async Task RefreshAsync()
    {
        if (Editor is { } editor && await editor.CallAsync("word.state()") is { } json && json != "null")
        {
            using var state = JsonDocument.Parse(json);
            ShowState(state.RootElement);
        }
    }

    /// <summary>Phím tắt của phần mềm, bấm lúc con trỏ ở trong hay ngoài vùng soạn thảo đều tới đây.</summary>
    internal void Press(string name)
    {
        switch (name)
        {
            case "save":
                SaveCommand.Execute(null);
                break;
            case "saveAs":
                SaveAsCommand.Execute(null);
                break;
            case "open":
                OpenCommand.Execute(null);
                break;
            case "new":
                NewCommand.Execute(null);
                break;
            case "print":
                Run("print");
                break;
            case "plain":
                PastePlainAsync().FireAndForget();
                break;
            case "pdf":
                ExportPdfCommand.Execute(null);
                break;
            case "close":
                CloseCommand.Execute(null);
                break;
            case "next" or "previous":
                tabs.SelectNextAsync(name == "next" ? 1 : -1).FireAndForget();
                break;
            case "full":
                FullScreen.Toggle();
                break;
            case "cut" or "copy" or "paste":
                Editor?.PressAsync(name).FireAndForget();
                break;
            case "escape":
                if (ShadDialog.CancelQuestion())
                {
                    break;
                }

                if (FormDialog.IsOpen)
                {
                    FormDialog.Cancel();
                }
                else if (!ShadOverlay.HasDialog && FullScreen.IsOn)
                {
                    FullScreen.Toggle();
                }

                break;
        }
    }

    /// <summary>Gọi một lệnh định dạng, chèn… của editor.js (hàm run).</summary>
    public void Run(string name, object? value = null)
    {
        if (Editor is { } editor)
        {
            editor.FocusText();
            editor.CallAsync($"word.run({JsonSerializer.Serialize(name)}, {JsonSerializer.Serialize(value)})").FireAndForget();
        }
    }

    [RelayCommand]
    private Task InsertPictureAsync() => RunBusyAsync(async () =>
    {
        if (Editor is not { } editor || await PdfOpener.PickAsync(PdfOpener.Options("Chèn ảnh", ".png", ".jpg", ".jpeg", ".gif", ".bmp", ".webp")) is not { } path)
        {
            return;
        }

        if (new FileInfo(path).Length > 40_000_000)
        {
            Toast.Warning("Ảnh quá lớn", "Hãy chọn ảnh dưới 40 MB.");
            return;
        }

        var type = Path.GetExtension(path).ToLowerInvariant() switch { ".png" => "image/png", ".gif" => "image/gif", ".bmp" => "image/bmp", ".webp" => "image/webp", _ => "image/jpeg" };
        var data = Convert.ToBase64String(await File.ReadAllBytesAsync(path));
        editor.FocusText();
        await editor.CallAsync($"word.focus(); word.picture('{type}', '{data}'); 1");
    }, "Không chèn được ảnh");

    /// <summary>Chèn phần chữ của một file .docx hoặc .txt vào chỗ con trỏ.</summary>
    [RelayCommand]
    private Task InsertFileTextAsync() => RunBusyAsync(async () =>
    {
        if (await PdfOpener.PickAsync(PdfOpener.Options("Chèn chữ từ file", ".docx", ".txt")) is not { } path)
        {
            return;
        }

        var text = await Task.Run(() => Path.GetExtension(path).Equals(".docx", StringComparison.OrdinalIgnoreCase) ? DocxFile.Open(File.ReadAllBytes(path)).PlainText() : File.ReadAllText(path));
        if (string.IsNullOrWhiteSpace(text))
        {
            Toast.Info("File này không có chữ");
            return;
        }

        Run("plain", text);
    }, "Không đọc được file");

    /// <summary>Gọi công cụ chụp một phần màn hình của Windows; ảnh nằm ở bảng tạm.</summary>
    /// <summary>Nói thay gõ bằng công cụ có sẵn của Windows (Win+H): chữ hiện ở chỗ con trỏ.</summary>
    [RelayCommand]
    private async Task DictateAsync()
    {
        if (Editor is not { } editor)
        {
            return;
        }

        editor.FocusText();
        await editor.CallAsync("word.focus()");
        if (!VoiceTyping.IsVietnamese)
        {
            Toast.Info("Bàn phím đang không phải tiếng Việt", "Windows nghe theo ngôn ngữ bàn phím. Muốn nói tiếng Việt thì bấm Win + phím cách để chuyển sang Tiếng Việt.");
        }

        VoiceTyping.Toggle();
    }

    /// <summary>Thêm công cụ cho Trợ lý AI bằng máy chủ MCP.</summary>
    [RelayCommand]
    private Task AddInsAsync() => new McpServersDialog(mcpHost).ShowAsync();

    [RelayCommand]
    private Task ScreenshotAsync() => RunBusyAsync(async () =>
    {
        Toast.Info("Quét chọn phần muốn chụp", "Chụp xong bấm Ctrl+V để dán vào tài liệu.");
        await Launcher.Default.OpenAsync(new Uri("ms-screenclip:"));
    }, "Không mở được công cụ chụp màn hình của Windows");

    /// <summary>Mở bảng chia sẻ của Windows với file đã lưu.</summary>
    [RelayCommand]
    private Task ShareAsync() => RunBusyAsync(async () =>
    {
        if (CurrentPath is not null && !HasUnsavedChanges || await SaveCoreAsync())
        {
            await Share.Default.RequestAsync(new ShareFileRequest(FileName, new ShareFile(CurrentPath!)));
        }
    }, "Không chia sẻ được");

    [RelayCommand]
    private void ShowFolder()
    {
        if (CurrentPath is { } path)
        {
            PdfExporter.ShowInFolder(path);
        }
        else
        {
            Toast.Info("Tài liệu chưa lưu", "Lưu thành file rồi mới có thư mục để mở.");
        }
    }

    // ---- Trộn thư ----

    private List<string[]> _recipients = [];

    /// <summary>Tên các cột trong danh sách người nhận, để chèn vào thư dưới dạng «Tên cột».</summary>
    internal IReadOnlyList<string> MergeFields { get; private set; } = [];

    [RelayCommand]
    private Task PickRecipientsAsync() => RunBusyAsync(async () =>
    {
        if (await PdfOpener.PickAsync(PdfOpener.Options("Chọn danh sách người nhận", ".csv", ".txt")) is not { } path)
        {
            return;
        }

        var text = await File.ReadAllTextAsync(path);
        if (text.Contains('\uFFFD'))
        {
            Toast.Warning("Danh sách bị lỗi dấu tiếng Việt", "Trong Excel hãy chọn Lưu thành, kiểu “CSV UTF-8”, rồi chọn lại file.");
            return;
        }

        var rows = ReadCsv(text);
        if (rows.Count < 2)
        {
            Toast.Warning("Danh sách chưa có người nhận", "Dòng đầu là tên các cột, mỗi dòng sau là một người.");
            return;
        }

        MergeFields = [.. rows[0].Select(n => n.Trim()).Where(n => n.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase)];
        _recipients = rows;
        Toast.Success($"Đã nạp {rows.Count - 1} người nhận", $"Các cột: {string.Join(", ", MergeFields)}");
    }, "Không đọc được danh sách");

    /// <summary>Đọc CSV: ô cách nhau bằng tab, chấm phẩy hoặc phẩy (loại có nhiều nhất ở dòng đầu), ô có dấu nháy kép được phép xuống dòng.</summary>
    private static List<string[]> ReadCsv(string text)
    {
        var head = text.Split('\n')[0];
        var separator = new[] { '\t', ';', ',' }.MaxBy(c => head.Count(x => x == c));
        var (rows, row, cell, isQuoted) = (new List<string[]>(), new List<string>(), new System.Text.StringBuilder(), false);
        for (var i = 0; i < text.Length; i++)
        {
            var c = text[i];
            if (isQuoted)
            {
                if (c != '"')
                {
                    cell.Append(c);
                }
                else if (i + 1 < text.Length && text[i + 1] == '"')
                {
                    cell.Append('"');
                    i++;
                }
                else
                {
                    isQuoted = false;
                }
            }
            else if (c == '"' && cell.Length == 0)
            {
                isQuoted = true;
            }
            else if (c == separator)
            {
                EndCell();
            }
            else if (c == '\n')
            {
                EndRow();
            }
            else if (c != '\r')
            {
                cell.Append(c);
            }
        }

        EndRow();
        return rows;

        void EndCell()
        {
            row.Add(cell.ToString());
            cell.Clear();
        }

        void EndRow()
        {
            EndCell();
            if (row.Any(x => x.Trim().Length > 0))
            {
                rows.Add([.. row]);
            }

            row.Clear();
        }
    }

    /// <summary>Mỗi người nhận một file .docx, các ô «Tên cột» được thay bằng thông tin của người đó.</summary>
    [RelayCommand]
    private Task FinishMergeAsync() => RunBusyAsync(async () =>
    {
        if (_recipients.Count < 2)
        {
            Toast.Info("Chưa có danh sách người nhận", "Bấm “Chọn Người nhận” trước.");
            return;
        }

        if (!await licenseDialog.AllowAsync() || await FolderDialog.ShowAsync() is not { } folder || await CollectAsync(ask: false) is not { } letter)
        {
            return;
        }

        var (names, rows) = (_recipients[0], _recipients.Skip(1).ToList());
        var last = string.Empty;
        await Task.Run(() =>
        {
            for (var i = 0; i < rows.Count; i++)
            {
                var values = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                for (var c = 0; c < names.Length; c++)
                {
                    if (names[c].Trim() is { Length: > 0 } name)
                    {
                        values.TryAdd(name, c < rows[i].Length ? rows[i][c].Trim() : string.Empty);
                    }
                }

                var title = string.Concat(rows[i][0].Trim().Split(Path.GetInvalidFileNameChars()));
                var start = Path.Combine(folder, $"{i + 1:000} {(title.Length > 60 ? title[..60] : title)}".TrimEnd(' ', '.'));
                var path = start + ".docx";
                for (var copy = 2; File.Exists(path); copy++)
                {
                    path = $"{start} ({copy}).docx"; // không đè lên file có sẵn
                }

                File.WriteAllBytes(path, DocxFile.Fill(letter.Content, values));
                last = path;
            }
        });
        Toast.Show(ToastKind.Success, $"Đã tạo {rows.Count} thư", folder, 8000, "Mở thư mục", () => PdfExporter.ShowInFolder(last));
    }, "Không trộn thư được");

    // ---- Lưu ----

    [RelayCommand]
    private Task SaveAsync() => RunBusyAsync(async () => await SaveCoreAsync(), "Không lưu được");

    [RelayCommand]
    private Task SaveAsAsync() => RunBusyAsync(async () => await SaveAsCoreAsync(), "Không lưu được");

    private Task<bool> SaveCoreAsync() => CurrentPath is { } path ? WriteAsync(path) : SaveAsCoreAsync();

    private async Task<bool> SaveAsCoreAsync()
    {
        var folder = Path.GetDirectoryName(CurrentPath) ?? Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);
        if (await SavePdfDialog.ShowAsync(folder, FileName, Filter, "docx") is not { } path)
        {
            return false;
        }

        if (tabs.Find(path, this) is not null)
        {
            Toast.Warning("File này đang mở ở tab khác", "Hãy chọn tên khác, hoặc đóng tab đó trước.");
            return false;
        }

        return await WriteAsync(path);
    }

    /// <summary>Lấy nội dung đang soạn. null là người dùng không đồng ý bỏ phần không giữ được.</summary>
    private async Task<DocxSave?> CollectAsync(bool ask)
    {
        var json = Editor is { } editor ? await editor.CallAsync("word.save()") : "null";
        if (json == "null")
        {
            throw new InvalidOperationException("Không lấy được nội dung đang soạn. Hãy thử lại.");
        }

        var file = _file!;
        var result = await Task.Run(() => file.Save(json));
        List<string> warnings = [.. result.Lost];
        if (file.IsSigned && HasUnsavedChanges)
        {
            warnings.Add("chữ ký điện tử (file đã sửa thì chữ ký không còn giá trị)");
        }

        var lost = string.Join("\n• ", warnings);
        if (ask && lost.Length > 0 && lost != _agreed)
        {
            if (!await AppNavigator.ConfirmAsync("Có phần sẽ mất khi lưu", $"Bạn đã xoá, hoặc phần mềm không giữ được:\n• {lost}\n\nBấm Huỷ rồi Hoàn tác (Ctrl+Z) nếu bạn xoá nhầm.", "Vẫn lưu", kind: MessageKind.Replace))
            {
                return null;
            }

            _agreed = lost;
        }

        return result;
    }

    private async Task<bool> WriteAsync(string path)
    {
        if (!await licenseDialog.AllowAsync())
        {
            return false;
        }

        var isSame = string.Equals(path, CurrentPath, StringComparison.OrdinalIgnoreCase);
        if (isSame && File.Exists(path) && File.GetLastWriteTimeUtc(path) != _diskTime
            && !await AppNavigator.ConfirmAsync("File đã bị sửa ở nơi khác", $"“{FileName}” được ghi lại bởi chương trình khác sau khi bạn mở. Lưu bây giờ sẽ đè lên bản đó.", "Vẫn lưu đè", kind: MessageKind.Replace))
        {
            return false;
        }

        _isSaving = true;
        try
        {
            if (await CollectAsync(ask: true) is not { } result)
            {
                return false;
            }

            var status = await ReplaceAsync(path, result.Content);
            if (status != PdfSaveStatus.Success)
            {
                Log.Warning("Lưu file Word không được: {Status}", status);
                Toast.Error("Không lưu được", PdfExporter.Reason(status));
                return false;
            }

            (_lastSaved, _diskTime) = (result.Content, File.GetLastWriteTimeUtc(path));
            CurrentPath = path;
            (_backup, _isBackup) = (null, false);
            await Editor!.CallAsync($"word.saved({result.Version})");
            await RefreshAsync();
            if (!HasUnsavedChanges)
            {
                await recovery.ClearAsync();
            }
        }
        finally
        {
            _isSaving = false;
        }

        recent.Add(path);
        Toast.Show(ToastKind.Success, "Đã lưu", Path.GetFileName(path), 8000, "Mở thư mục", () => PdfExporter.ShowInFolder(path));
        return true;
    }

    // Ghi ra file tạm rồi mới thay: tắt máy, đầy ổ giữa chừng thì file cũ còn nguyên.
    private static async Task<PdfSaveStatus> ReplaceAsync(string path, byte[] content)
    {
        var draft = $"{path}.{Guid.NewGuid():N}.tmp";
        try
        {
            var status = await PdfExporter.WriteAsync(draft, content);
            if (status == PdfSaveStatus.Success)
            {
                File.Move(draft, path, overwrite: true);
            }

            return status;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // File đích chỉ đọc cũng báo là không có quyền; đang mở ở Word thì tuỳ máy báo một trong hai lỗi.
            return ex is IOException || !IsReadOnly(path) ? PdfSaveStatus.FileInUse : PdfSaveStatus.AccessDenied;
        }
        finally
        {
            try
            {
                File.Delete(draft);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                Log.Warning(ex, "Không xoá được file tạm");
            }
        }
    }

    private static bool IsReadOnly(string path) => File.Exists(path) && File.GetAttributes(path).HasFlag(FileAttributes.ReadOnly);

    [RelayCommand]
    private Task ExportPdfAsync() => RunBusyAsync(async () =>
    {
        if (Editor is not { } editor)
        {
            return;
        }

        var folder = Path.GetDirectoryName(CurrentPath) ?? Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);
        if (await SavePdfDialog.ShowAsync(folder, Path.GetFileNameWithoutExtension(FileName) + ".pdf") is not { } path)
        {
            return;
        }

        if (tabs.Find(path) is not null)
        {
            Toast.Warning("File PDF này đang mở ở tab khác", "Hãy chọn tên khác, hoặc đóng tab đó trước.");
            return;
        }

        var (source, target) = (Path.Combine(Path.GetTempPath(), $"{Guid.NewGuid():N}.docx"), Path.Combine(Path.GetTempPath(), $"{Guid.NewGuid():N}.pdf"));
        try
        {
            byte[] content;
            if (OfficeToPdf.IsInstalled(OfficeApp.Word))
            {
                await File.WriteAllBytesAsync(source, (await CollectAsync(ask: false))!.Content);
                Toast.Info("Đang xuất PDF…", "Microsoft Word đang chuyển ở phía sau, chờ một chút.");
                await OfficeToPdf.ConvertAsync(OfficeApp.Word, source, target);
                content = await File.ReadAllBytesAsync(target);
            }
            else
            {
                content = await editor.ToPdfAsync(); // máy không có Word: in thẳng từ trang đang soạn
            }

            var status = await PdfExporter.WriteAsync(path, content);
            if (status == PdfSaveStatus.Success)
            {
                Toast.Show(ToastKind.Success, "Đã xuất PDF", Path.GetFileName(path), 8000, "Mở xem", () => tabs.OpenFilesAsync([path]).FireAndForget());
            }
            else
            {
                Toast.Error("Không ghi được file", PdfExporter.Reason(status));
            }
        }
        finally
        {
            File.Delete(source);
            File.Delete(target);
        }
    }, "Không xuất được PDF");

    // ---- Đóng ----

    public bool MustAskBeforeClose => _isSaving || HasUnsavedChanges;

    [RelayCommand]
    private Task CloseAsync() => IsBusy ? Task.CompletedTask : tabs.CloseAsync(this);

    /// <summary>Có thay đổi chưa lưu thì hỏi. true là đóng được.</summary>
    public async Task<bool> ConfirmCloseAsync()
    {
        var close = false;
        await RunBusyAsync(async () =>
        {
            await RefreshAsync();
            close = !HasUnsavedChanges || await AppNavigator.AskSaveAsync("Lưu thay đổi trước khi đóng?", FileName) switch
            {
                true => await SaveCoreAsync(),
                false => true,
                null => false,
            };
        }, "Không lưu được");
        return close;
    }

    /// <summary>Tab đã gỡ khỏi cửa sổ.</summary>
    internal void Shutdown()
    {
        if (!_isClosed)
        {
            _isClosed = true;
            Editor?.Shutdown();
            Editor = null;
            recovery.ClearAsync().FireAndForget();
        }
    }

    /// <summary>Phần soạn thảo (WebView2) bị tắt đột ngột: chuẩn bị mở lại bản lưu gần nhất.</summary>
    internal void OnEditorCrashed()
    {
        if ((_backup ?? _lastSaved) is { } latest)
        {
            _file = DocxFile.Open(latest);
        }

        _isBackup = _backup is not null;
        (HasUnsavedChanges, _agreed, _seenVersion) = (_isBackup, string.Empty, 0);
        Toast.Error("Phần soạn thảo vừa bị tắt đột ngột", _isBackup ? "Đã mở lại bản sao lưu tự động gần nhất. Vài giây sửa cuối cùng có thể bị mất." : "Đã mở lại bản lưu gần nhất. Những gì sửa sau lần lưu đó không lấy lại được.");
    }
}
