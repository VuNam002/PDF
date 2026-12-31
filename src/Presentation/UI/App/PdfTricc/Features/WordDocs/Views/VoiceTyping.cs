#if WINDOWS
using System.Runtime.InteropServices;

namespace PdfTricc.Features.WordDocs.Views;

/// <summary>Khung "gõ bằng giọng nói" có sẵn của Windows. Windows chỉ cho mở bằng phím Win+H.</summary>
internal static class VoiceTyping
{
    private const byte WinKey = 0x5B;
    private const byte HKey = 0x48;
    private const uint Extended = 1;
    private const uint Released = 2;
    private const int Vietnamese = 0x2A;

    /// <summary>Windows nghe theo ngôn ngữ của bàn phím đang dùng.</summary>
    public static bool IsVietnamese => ((int)(GetKeyboardLayout(0) & 0xFFFF) & 0x3FF) == Vietnamese;

    /// <summary>Mở khung và bắt đầu nghe; đang nghe thì dừng.</summary>
    public static void Toggle()
    {
        keybd_event(WinKey, 0, Extended, 0);
        keybd_event(HKey, 0, 0, 0);
        keybd_event(HKey, 0, Released, 0);
        keybd_event(WinKey, 0, Extended | Released, 0);
    }

    [DllImport("user32")] private static extern nint GetKeyboardLayout(uint thread);

    [DllImport("user32")] private static extern void keybd_event(byte key, byte scan, uint flags, nuint extra);
}
#endif
