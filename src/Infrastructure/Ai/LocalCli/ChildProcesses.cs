using System.Diagnostics;
using System.Runtime.InteropServices;

namespace PdfTricc.Infrastructure.Ai.LocalCli;

/// <summary>Gắn tiến trình con vào app: app tắt kiểu gì (kể cả bị đóng ngang) thì Windows cũng tắt chúng theo.</summary>
internal static class ChildProcesses
{
    private const int ExtendedLimitInformation = 9;
    private const uint KillOnJobClose = 0x2000;

    // Không bao giờ đóng: Windows tự đóng khi app tắt, lúc đó các tiến trình con bị tắt theo.
    private static readonly nint Job = Create();

    public static void Add(Process process)
    {
        try
        {
            if (Job != 0)
            {
                _ = AssignProcessToJobObject(Job, process.Handle); // không gắn được cũng không sao, chỉ là không tự tắt theo
            }
        }
        catch (InvalidOperationException)
        {
            // đã thoát
        }
    }

    private static nint Create()
    {
        var job = CreateJobObjectW(0, null);
        var limits = new Limits { Flags = KillOnJobClose };
        if (job != 0)
        {
            _ = SetInformationJobObject(job, ExtendedLimitInformation, ref limits, Marshal.SizeOf<Limits>());
        }

        return job;
    }

    /// <summary>JOBOBJECT_EXTENDED_LIMIT_INFORMATION (64 bit); chỉ dùng đến cờ.</summary>
    [StructLayout(LayoutKind.Explicit, Size = 144)]
    private struct Limits
    {
        [FieldOffset(16)]
        public uint Flags;
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
    private static extern nint CreateJobObjectW(nint attributes, string? name);

    [DllImport("kernel32.dll")]
    private static extern bool SetInformationJobObject(nint job, int kind, ref Limits limits, int size);

    [DllImport("kernel32.dll")]
    private static extern bool AssignProcessToJobObject(nint job, nint process);
}
