#if WINDOWS
using System.Runtime.InteropServices;

namespace PdfTricc.Features.Home.Services;

public enum OfficeApp
{
    Word,
    Excel,
    PowerPoint,
}

/// <summary>Lỗi đã có sẵn câu giải thích cho người dùng.</summary>
public sealed class OfficeException(string message, Exception? inner = null) : Exception(message, inner);

/// <summary>
/// Chuyển file Word, Excel, PowerPoint ra PDF bằng chính phần mềm Office trên máy, nên trình bày giữ đúng như khi in từ Office.
/// Không dùng thư viện của Office lúc dựng phần mềm: gọi qua COM theo tên.
/// </summary>
internal static class OfficeToPdf
{
    private const int DisableMacros = 3;
    private const string WrongPassword = "x"; // file có mật khẩu thì báo lỗi ngay, không hiện hộp hỏi ở cửa sổ ẩn; file thường thì bỏ qua

    public static bool IsInstalled(OfficeApp app) => Type.GetTypeFromProgID($"{app}.Application") is not null;

    public static async Task ConvertAsync(OfficeApp app, string source, string target)
    {
        if (Type.GetTypeFromProgID($"{app}.Application") is not { } type)
        {
            throw new OfficeException($"Máy này chưa cài Microsoft {app}. Cần có {app} để chuyển file này ra PDF.");
        }

        if (IsLocked(source))
        {
            throw new OfficeException("File có mật khẩu hoặc bị hỏng. Hãy mở bằng Office, bỏ mật khẩu rồi thử lại.");
        }

        var done = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var thread = new Thread(() =>
        {
            try
            {
                Convert(app, type, source, target);
                done.SetResult();
            }
            catch (Exception ex)
            {
                done.SetException(new OfficeException($"{app} không chuyển được file này. Hãy thử mở file bằng {app} xem có lỗi không.", ex));
            }
            finally
            {
                // Còn giữ đối tượng nào thì Office ẩn vẫn chạy ngầm.
                GC.Collect();
                GC.WaitForPendingFinalizers();
            }
        })
        { IsBackground = true };
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        try
        {
            await done.Task.WaitAsync(TimeSpan.FromMinutes(5));
        }
        catch (TimeoutException ex)
        {
            throw new OfficeException($"{app} không phản hồi sau 5 phút.", ex);
        }
    }

    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
    private static void Convert(OfficeApp kind, Type type, string source, string target)
    {
        // PowerPoint chỉ chạy một bản: người dùng đang mở thì mình dùng chung, và không được tắt của họ.
        var shared = kind == OfficeApp.PowerPoint && System.Diagnostics.Process.GetProcessesByName("POWERPNT").Length > 0;
        dynamic app = Activator.CreateInstance(type)!;
        try
        {
            switch (kind)
            {
                case OfficeApp.Word:
                    app.Visible = false;
                    app.DisplayAlerts = 0;
                    app.AutomationSecurity = DisableMacros;
                    var document = app.Documents.Open(source, false, true, false, WrongPassword);
                    document.ExportAsFixedFormat(target, 17);
                    document.Close(0);
                    break;

                case OfficeApp.Excel:
                    app.DisplayAlerts = false;
                    app.AutomationSecurity = DisableMacros;
                    var workbook = app.Workbooks.Open(source, 0, true, Type.Missing, WrongPassword);
                    workbook.ExportAsFixedFormat(0, target);
                    workbook.Close(false);
                    break;

                default:
                    var slides = app.Presentations.Open(source, -1, 0, 0); // chỉ đọc, không hiện cửa sổ
                    try
                    {
                        slides.SaveAs(target, 32);
                    }
                    finally
                    {
                        slides.Close();
                    }

                    break;
            }
        }
        finally
        {
            if (!shared)
            {
                if (kind == OfficeApp.Word)
                {
                    app.Quit(0); // không lưu
                }
                else
                {
                    app.Quit();
                }
            }

            Marshal.FinalReleaseComObject((object)app);
        }
    }

    // File Office đời mới là file nén; đặt mật khẩu thì không còn là file nén nữa.
    private static bool IsLocked(string path)
    {
        if (!Path.GetExtension(path).ToLowerInvariant().EndsWith('x'))
        {
            return false;
        }

        using var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        return file.ReadByte() != 'P' || file.ReadByte() != 'K';
    }
}
#endif
