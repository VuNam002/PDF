#if WINDOWS
using System.Runtime.InteropServices;

namespace PdfTricc.Features.Editor.Services;

/// <summary>
/// Hộp "Lưu thành" của Windows. Không dùng FileSavePicker vì nó tạo sẵn file rỗng ở nơi lưu và không cho chọn thư mục mở đầu.
/// Hộp này tự hỏi khi trùng tên file đã có.
/// </summary>
internal static class SavePdfDialog
{
    private const int MaxPath = 32768;
    private const int OverwritePrompt = 0x2, HideReadOnly = 0x4, NoChangeDir = 0x8, PathMustExist = 0x800, Explorer = 0x80000;

    /// <summary>Đường dẫn người dùng chọn, null nếu huỷ.</summary>
    public static Task<string?> ShowAsync(string folder, string fileName, string filter = "File PDF (*.pdf)\0*.pdf\0", string extension = "pdf")
    {
        var owner = Microsoft.Maui.Controls.Application.Current?.Windows.FirstOrDefault()?.Handler?.PlatformView is Microsoft.UI.Xaml.Window window
            ? WinRT.Interop.WindowNative.GetWindowHandle(window)
            : IntPtr.Zero;
        var done = new TaskCompletionSource<string?>(TaskCreationOptions.RunContinuationsAsynchronously);
        var thread = new Thread(() =>
        {
            try
            {
                done.SetResult(Show(owner, folder, fileName, filter, extension));
            }
            catch (Exception ex)
            {
                done.SetException(ex);
            }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        return done.Task;
    }

    private static string? Show(IntPtr owner, string folder, string fileName, string filter, string extension)
    {
        var buffer = Marshal.AllocHGlobal(MaxPath * sizeof(char));
        try
        {
            var chars = (fileName + '\0').ToCharArray();
            Marshal.Copy(chars, 0, buffer, chars.Length);
            var options = new OpenFileName
            {
                Size = Marshal.SizeOf<OpenFileName>(),
                Owner = owner,
                Filter = filter,
                FilterIndex = 1,
                File = buffer,
                MaxFile = MaxPath,
                InitialDir = folder,
                Title = "Lưu thành",
                DefaultExtension = extension,
                Flags = OverwritePrompt | HideReadOnly | NoChangeDir | PathMustExist | Explorer,
            };
            if (GetSaveFileName(ref options))
            {
                return Marshal.PtrToStringUni(buffer);
            }

            var error = CommDlgExtendedError();
            return error == 0 ? null : throw new InvalidOperationException($"Không mở được hộp chọn nơi lưu (mã {error:X}).");
        }
        finally
        {
            Marshal.FreeHGlobal(buffer);
        }
    }

    [DllImport("comdlg32", EntryPoint = "GetSaveFileNameW", CharSet = CharSet.Unicode)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetSaveFileName(ref OpenFileName options);

    [DllImport("comdlg32")]
    private static extern int CommDlgExtendedError();

    // OPENFILENAMEW
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct OpenFileName
    {
        public int Size;
        public IntPtr Owner;
        public IntPtr Instance;
        public string Filter;
        public IntPtr CustomFilter;
        public int MaxCustomFilter;
        public int FilterIndex;
        public IntPtr File;
        public int MaxFile;
        public IntPtr FileTitle;
        public int MaxFileTitle;
        public string InitialDir;
        public string Title;
        public int Flags;
        public short FileOffset;
        public short FileExtension;
        public string DefaultExtension;
        public IntPtr CustomData;
        public IntPtr Hook;
        public IntPtr TemplateName;
        public IntPtr Reserved1;
        public int Reserved2;
        public int FlagsEx;
    }
}
#endif
