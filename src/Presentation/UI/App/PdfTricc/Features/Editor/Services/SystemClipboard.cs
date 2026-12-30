#if WINDOWS
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.WindowsRuntime;
using Clipboard = global::Windows.ApplicationModel.DataTransfer.Clipboard;
using DataPackage = global::Windows.ApplicationModel.DataTransfer.DataPackage;
using StandardDataFormats = global::Windows.ApplicationModel.DataTransfer.StandardDataFormats;

namespace PdfTricc.Features.Editor.Services;

/// <summary>Bộ nhớ tạm của Windows: chữ chép ra để dán ở chương trình khác, và chữ chép từ Word, trình duyệt để dán vào trang.</summary>
internal static class SystemClipboard
{
    [DllImport("user32")] private static extern uint GetClipboardSequenceNumber();

    /// <summary>Đổi mỗi khi có chương trình chép thứ khác vào bộ nhớ tạm.</summary>
    public static uint Version => GetClipboardSequenceNumber();

    public static void SetText(string text)
    {
        try
        {
            var data = new DataPackage();
            data.SetText(text.ReplaceLineEndings("\r\n"));
            Clipboard.SetContent(data);
            Clipboard.Flush();
        }
        catch (COMException ex)
        {
            Log.Warning(ex, "Bộ nhớ tạm đang bị chương trình khác giữ"); // vẫn dán được trong phần mềm này
        }
    }

    /// <summary>Chép một ảnh PNG vào bộ nhớ tạm. false là bộ nhớ tạm đang bị chương trình khác giữ.</summary>
    public static async Task<bool> SetPictureAsync(byte[] png)
    {
        try
        {
            var stream = new global::Windows.Storage.Streams.InMemoryRandomAccessStream();
            await stream.WriteAsync(png.AsBuffer());
            stream.Seek(0);
            var data = new DataPackage();
            data.SetBitmap(global::Windows.Storage.Streams.RandomAccessStreamReference.CreateFromStream(stream));
            Clipboard.SetContent(data);
            Clipboard.Flush();
            return true;
        }
        catch (COMException ex)
        {
            Log.Warning(ex, "Không chép được ảnh vào bộ nhớ tạm");
            return false;
        }
    }

    /// <summary>Hình trong bộ nhớ tạm (ảnh chụp màn hình, hình chép từ Word, trình duyệt), null nếu không có.</summary>
    public static async Task<Application.Common.Models.PdfPicture?> GetPictureAsync()
    {
        try
        {
            var data = Clipboard.GetContent();
            if (!data.Contains(StandardDataFormats.Bitmap))
            {
                return null;
            }

            using var stream = await (await data.GetBitmapAsync()).OpenReadAsync();
            return await ImageFiles.LoadAsync(stream);
        }
        catch (COMException ex)
        {
            Log.Warning(ex, "Không đọc được hình trong bộ nhớ tạm");
            return null;
        }
    }

    /// <summary>Có hình hoặc file chép từ Windows mà không có chữ (chép ô Excel thì có cả hai, khi đó dán chữ).</summary>
    public static bool HasPictureOrFiles()
    {
        try
        {
            var data = Clipboard.GetContent();
            return data.Contains(StandardDataFormats.StorageItems) || (data.Contains(StandardDataFormats.Bitmap) && !data.Contains(StandardDataFormats.Text));
        }
        catch (COMException)
        {
            return false;
        }
    }

    /// <summary>Đường dẫn các file vừa chép trong Windows Explorer, và hình (JPEG) nếu vừa chép hình.</summary>
    public static async Task<(IReadOnlyList<string> Files, byte[]? Picture)> GetPictureOrFilesAsync()
    {
        try
        {
            var data = Clipboard.GetContent();
            if (data.Contains(StandardDataFormats.StorageItems))
            {
                return ((await data.GetStorageItemsAsync()).OfType<global::Windows.Storage.StorageFile>().Select(file => file.Path).Where(path => path.Length > 0).ToList(), null);
            }

            if (data.Contains(StandardDataFormats.Bitmap))
            {
                using var stream = await (await data.GetBitmapAsync()).OpenReadAsync();
                return ([], await ImageFiles.ToSmallJpegAsync(stream));
            }
        }
        catch (COMException ex)
        {
            Log.Warning(ex, "Không đọc được bộ nhớ tạm");
        }

        return ([], null);
    }

    /// <summary>Chữ thường trong bộ nhớ tạm, null nếu không có.</summary>
    public static async Task<string?> GetTextAsync()
    {
        try
        {
            var data = Clipboard.GetContent();
            return data.Contains(StandardDataFormats.Text) && await data.GetTextAsync() is { } text && !string.IsNullOrWhiteSpace(text) ? text : null;
        }
        catch (COMException ex)
        {
            Log.Warning(ex, "Không đọc được bộ nhớ tạm");
            return null;
        }
    }
}
#endif
