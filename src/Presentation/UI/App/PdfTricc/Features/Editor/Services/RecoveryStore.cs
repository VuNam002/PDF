using System.Text;
using System.Text.Json;
using PdfTricc.Application.Common.Interfaces;
using PdfTricc.Application.Common.Models;

namespace PdfTricc.Features.Editor.Services;

/// <summary>
/// Bản sao lưu của file đang sửa, để lấy lại khi máy tắt đột ngột (F15). Nằm trong thư mục dữ liệu của app trên máy này,
/// xoá ngay khi đã lưu hoặc đóng file. File .json được giữ mở suốt phiên: mở được nó nghĩa là phiên đó đã chết.
/// </summary>
public sealed class RecoveryStore(string folder)
{
    private static readonly TimeSpan Quiet = TimeSpan.FromSeconds(10);

    private readonly SemaphoreSlim _gate = new(1, 1);
    private CancellationTokenSource? _waiting;
    private Entry? _current;
    private TimeSpan _lastDuration;

    /// <param name="Info">File .json đang giữ khoá.</param>
    public sealed record Entry(string OriginalPath, DateTime Time, string Backup, FileStream Info)
    {
        public bool IsWord => Path.GetExtension(Backup) == ".docx";
    }

    private sealed record Details(string OriginalPath, DateTime Time);

    /// <summary>Gọi sau mỗi lần sửa. Ghi khi đã ngừng sửa một lúc; file nặng thì ghi thưa hơn để không làm chậm máy.</summary>
    public void Changed(IPdfDocument document) => Changed(document.Path, ".pdf", document.BackupAsync);

    /// <param name="extension">".pdf" hoặc ".docx".</param>
    /// <param name="write">Ghi nội dung hiện tại ra đường dẫn này.</param>
    public void Changed(string originalPath, string extension, Func<string, Task<PdfSaveStatus>> write)
    {
        _waiting?.Cancel();
        _waiting = new CancellationTokenSource();
        WriteLaterAsync(originalPath, extension, write, _waiting.Token).FireAndForget();
    }

    private async Task WriteLaterAsync(string originalPath, string extension, Func<string, Task<PdfSaveStatus>> write, CancellationToken stop)
    {
        try
        {
            await Task.Delay(Quiet + 10 * _lastDuration, stop);
            await WriteAsync(originalPath, extension, write, stop);
        }
        catch (OperationCanceledException)
        {
            // có thay đổi mới, hoặc đã lưu
        }
        catch (Exception ex)
        {
            Log.Warning(ex, "Không ghi được bản sao lưu"); // không làm phiền người dùng vì việc chạy ngầm
        }
    }

    private async Task WriteAsync(string originalPath, string extension, Func<string, Task<PdfSaveStatus>> write, CancellationToken stop)
    {
        await _gate.WaitAsync(stop);
        try
        {
            stop.ThrowIfCancellationRequested();
            Directory.CreateDirectory(folder);
            var id = Guid.NewGuid().ToString("N");
            var backup = Path.Combine(folder, id + extension);
            var watch = System.Diagnostics.Stopwatch.StartNew();
            var status = await write(backup);
            _lastDuration = watch.Elapsed;
            if (status != PdfSaveStatus.Success)
            {
                Log.Warning("Không ghi được bản sao lưu: {Status}", status);
                return;
            }

            // Ghi xong bản mới rồi mới bỏ bản cũ.
            var info = new FileStream(Path.Combine(folder, id + ".json"), FileMode.CreateNew, FileAccess.ReadWrite, FileShare.Read);
            info.Write(Encoding.UTF8.GetBytes(JsonSerializer.Serialize(new Details(originalPath, DateTime.Now))));
            info.Flush(flushToDisk: true);
            var old = _current;
            _current = new Entry(originalPath, DateTime.Now, backup, info);
            Delete(old);
        }
        finally
        {
            _gate.Release();
        }
    }

    /// <summary>File đã lưu hoặc đã đóng: bỏ bản sao lưu.</summary>
    public async Task ClearAsync()
    {
        _waiting?.Cancel();
        await _gate.WaitAsync();
        try
        {
            Delete(_current);
            _current = null;
        }
        finally
        {
            _gate.Release();
        }
    }

    /// <summary>Các bản sao lưu do lần chạy trước để lại, mới nhất đứng đầu. Người gọi phải Adopt, Delete hoặc Release từng bản.</summary>
    public List<Entry> FindLeftovers()
    {
        var found = new List<Entry>();
        if (!Directory.Exists(folder))
        {
            return found;
        }

        foreach (var file in Directory.GetFiles(folder, "*.json"))
        {
            FileStream? info = null;
            try
            {
                info = new FileStream(file, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
                var backup = Path.ChangeExtension(file, ".pdf");
                if (!File.Exists(backup))
                {
                    backup = Path.ChangeExtension(file, ".docx");
                }

                if (File.Exists(backup) && JsonSerializer.Deserialize<Details>(info) is { OriginalPath: not null } details)
                {
                    found.Add(new Entry(details.OriginalPath, details.Time, backup, info));
                    info = null;
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
            {
                // cửa sổ khác đang giữ, hoặc máy tắt đúng lúc đang ghi
            }
            finally
            {
                info?.Dispose();
            }
        }

        return [.. found.OrderByDescending(e => e.Time)];
    }

    /// <summary>Đã mở lại bản này: giữ nó tới khi người dùng lưu, phòng khi máy lại tắt.</summary>
    public async Task AdoptAsync(Entry entry)
    {
        await ClearAsync();
        _current = entry;
    }

    public static void Release(Entry entry) => entry.Info.Dispose();

    public static void Delete(Entry? entry)
    {
        if (entry is null)
        {
            return;
        }

        entry.Info.Dispose();
        try
        {
            File.Delete(entry.Backup);
            File.Delete(entry.Info.Name);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Log.Warning(ex, "Không xoá được bản sao lưu");
        }
    }
}
