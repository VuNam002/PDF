using System.ComponentModel;
using System.Diagnostics;
using System.Text;
using PdfTricc.Application.Common.Ai;
using PdfTricc.Infrastructure.Ai.Bridge;

namespace PdfTricc.Infrastructure.Ai.LocalCli;

/// <summary>Chạy ẩn chương trình AI cài trên máy (Claude Code, Antigravity).</summary>
internal static class CliProcess
{
    /// <summary>Tìm file chạy ở <paramref name="usual"/> (nơi bộ cài đặt vào) rồi tới PATH.</summary>
    public static string? Find(string file, string usual) =>
        (Environment.GetEnvironmentVariable("PATH") ?? string.Empty).Split(Path.PathSeparator).Prepend(usual)
            .Select(folder => Path.Combine(folder.Trim().Trim('"'), file))
            .FirstOrDefault(path => Path.IsPathRooted(path) && File.Exists(path));

    /// <param name="hidden">Biến môi trường không cho chương trình thấy.</param>
    public static Process Start(string name, string path, IEnumerable<string> arguments, string? folder, params string[] hidden)
    {
        var start = new ProcessStartInfo(path)
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardInputEncoding = ToolBridge.Utf8,
            StandardOutputEncoding = ToolBridge.Utf8,
            StandardErrorEncoding = ToolBridge.Utf8,
            WorkingDirectory = folder ?? Path.GetTempPath(),
        };
        foreach (var argument in arguments)
        {
            start.ArgumentList.Add(argument);
        }

        foreach (var variable in hidden)
        {
            start.Environment.Remove(variable);
        }

        try
        {
            var process = Process.Start(start) ?? throw new ChatModelException($"Không chạy được {name}.");
            ChildProcesses.Add(process);
            return process;
        }
        catch (Win32Exception error)
        {
            throw new ChatModelException($"Không chạy được {name}: {error.Message}");
        }
    }

    public static void Kill(Process process)
    {
        try
        {
            if (!process.HasExited)
            {
                process.Kill(entireProcessTree: true);
            }
        }
        catch (Exception error) when (error is InvalidOperationException or Win32Exception or AggregateException)
        {
            // đã thoát
        }
    }

    public static void DeleteFolder(string folder)
    {
        try
        {
            Directory.Delete(folder, recursive: true);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            // còn tiến trình con đang giữ; mã phiên bên trong đã hết hiệu lực
        }
    }

    /// <summary>Câu hỏi mới, kèm hội thoại trước đó vì mỗi câu là một lần chạy riêng.</summary>
    public static string Prompt(IReadOnlyList<ChatMessage> messages)
    {
        var question = messages[^1].Content;
        var past = messages.Take(messages.Count - 1).Where(m => m.Text.Length > 0).ToList();
        if (past.Count == 0)
        {
            return question;
        }

        var builder = new StringBuilder("Hội thoại từ trước đến giờ:\n");
        foreach (var message in past)
        {
            builder.Append(message.Role == ChatRole.User ? "\n[Người dùng]\n" : "\n[Trợ lý]\n").Append(message.Content).Append('\n');
        }

        return builder.Append("\n---\nCâu hỏi mới, hãy trả lời câu này:\n").Append(question).ToString();
    }
}
