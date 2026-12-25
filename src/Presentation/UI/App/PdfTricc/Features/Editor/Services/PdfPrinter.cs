#if WINDOWS
using System.ComponentModel;
using System.Runtime.InteropServices;
using PdfTricc.Application.Common.Interfaces;

namespace PdfTricc.Features.Editor.Services;

/// <summary>In qua hộp thoại in của Windows (F16). Mỗi trang được vẽ thành ảnh nên bản in giống hệt trên màn hình.</summary>
internal static class PdfPrinter
{
    private const double Dpi = 300;
    private const int PageNumbers = 0x2, NoSelection = 0x4, ReturnDc = 0x100, UseDriverCopies = 0x40000;
    private const int HorzRes = 8, VertRes = 10, LogPixelsX = 88, LogPixelsY = 90, PhysicalWidth = 110, PhysicalHeight = 111, OffsetX = 112, OffsetY = 113;
    private const int Halftone = 4, SrcCopy = 0xCC0020;

    /// <summary>Số trang đã gửi tới máy in, 0 nếu người dùng huỷ.</summary>
    public static Task<int> PrintAsync(IPdfDocument document, string name, int currentPage)
    {
        var owner = Microsoft.Maui.Controls.Application.Current?.Windows.FirstOrDefault()?.Handler?.PlatformView is Microsoft.UI.Xaml.Window window
            ? WinRT.Interop.WindowNative.GetWindowHandle(window)
            : IntPtr.Zero;
        var done = new TaskCompletionSource<int>(TaskCreationOptions.RunContinuationsAsynchronously);
        var thread = new Thread(() =>
        {
            try
            {
                done.SetResult(Run(owner, document, name, currentPage));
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

    private static int Run(IntPtr owner, IPdfDocument document, string name, int currentPage)
    {
        var count = document.Pages.Count;
        var options = new PrintDialog
        {
            Size = Marshal.SizeOf<PrintDialog>(),
            Owner = owner,
            Flags = NoSelection | ReturnDc | UseDriverCopies,
            FromPage = (ushort)(currentPage + 1),
            ToPage = (ushort)(currentPage + 1),
            MinPage = 1,
            MaxPage = (ushort)Math.Min(count, ushort.MaxValue),
            Copies = 1,
        };
        try
        {
            if (!PrintDlg(ref options))
            {
                var error = CommDlgExtendedError();
                return error switch
                {
                    0 => 0,
                    0x1008 => throw new InvalidOperationException("Máy này chưa cài máy in nào."),
                    _ => throw new InvalidOperationException($"Không mở được hộp thoại in (mã {error:X})."),
                };
            }

            var pages = (options.Flags & PageNumbers) != 0
                ? Enumerable.Range(options.FromPage - 1, Math.Max(0, Math.Min(count, options.ToPage) - options.FromPage + 1)).ToList()
                : [.. Enumerable.Range(0, count)];
            Print(options.Dc, document, pages, name);
            return pages.Count;
        }
        finally
        {
            if (options.Dc != IntPtr.Zero)
            {
                DeleteDC(options.Dc);
            }

            GlobalFree(options.DevMode);
            GlobalFree(options.DevNames);
        }
    }

    /// <param name="output">Ghi ra file thay vì in ra giấy, chỉ với máy in ảo.</param>
    internal static void Print(IntPtr dc, IPdfDocument document, IReadOnlyList<int> pages, string name, string? output = null)
    {
        var info = new DocInfo { Size = Marshal.SizeOf<DocInfo>(), Name = name, Output = output };
        Check(StartDoc(dc, ref info) > 0);
        try
        {
            foreach (var page in pages)
            {
                Check(StartPage(dc) > 0);
                Draw(dc, document, page);
                Check(EndPage(dc) > 0);
            }

            Check(EndDoc(dc) > 0);
        }
        catch
        {
            AbortDoc(dc);
            throw;
        }
    }

    private static void Draw(IntPtr dc, IPdfDocument document, int index)
    {
        var size = document.Pages[index];
        var bmp = document.RenderAsync(index, (int)(size.Width / 72 * Dpi)).GetAwaiter().GetResult() ?? throw new InvalidOperationException($"Không đọc được trang {index + 1}.");
        var data = BitConverter.ToInt32(bmp, 10);
        var (width, height) = (BitConverter.ToInt32(bmp, 18), Math.Abs(BitConverter.ToInt32(bmp, 22)));
        var pixels = MemoryMarshal.Cast<byte, int>(bmp.AsSpan(data, width * height * 4)).ToArray();
        var (pageWidth, pageHeight) = (size.Width, size.Height);

        var (dpiX, dpiY) = (GetDeviceCaps(dc, LogPixelsX), GetDeviceCaps(dc, LogPixelsY));
        var (paperWidth, paperHeight) = (GetDeviceCaps(dc, PhysicalWidth) * 72.0 / dpiX, GetDeviceCaps(dc, PhysicalHeight) * 72.0 / dpiY);
        if (pageWidth > pageHeight != paperWidth > paperHeight && Math.Abs(pageWidth - pageHeight) > 1)
        {
            (pixels, width, height) = (Turn(pixels, width, height), height, width);
            (pageWidth, pageHeight) = (pageHeight, pageWidth);
        }

        // Vừa khổ giấy thì in đúng cỡ thật; to hơn thì thu nhỏ vào vùng máy in in được.
        var scale = 1.0;
        if (pageWidth > paperWidth + 3 || pageHeight > paperHeight + 3)
        {
            scale = Math.Min(GetDeviceCaps(dc, HorzRes) * 72.0 / dpiX / pageWidth, GetDeviceCaps(dc, VertRes) * 72.0 / dpiY / pageHeight);
        }

        var x = (paperWidth - pageWidth * scale) / 2 * dpiX / 72 - GetDeviceCaps(dc, OffsetX);
        var y = (paperHeight - pageHeight * scale) / 2 * dpiY / 72 - GetDeviceCaps(dc, OffsetY);
        var header = new BitmapHeader { Size = 40, Width = width, Height = -height, Planes = 1, BitCount = 32 };
        SetStretchBltMode(dc, Halftone);
        SetBrushOrgEx(dc, 0, 0, IntPtr.Zero);
        var lines = StretchDIBits(dc, (int)Math.Round(x), (int)Math.Round(y), (int)Math.Round(pageWidth * scale * dpiX / 72), (int)Math.Round(pageHeight * scale * dpiY / 72),
            0, 0, width, height, pixels, ref header, 0, SrcCopy);
        Check(lines is not 0 and not -1);
    }

    /// <summary>Xoay ngược chiều kim đồng hồ 90 độ, để trang ngang nằm vừa giấy dọc và ngược lại.</summary>
    private static int[] Turn(int[] pixels, int width, int height)
    {
        var turned = new int[pixels.Length];
        Parallel.For(0, width, x =>
        {
            for (var y = 0; y < height; y++)
            {
                turned[(width - 1 - x) * height + y] = pixels[y * width + x];
            }
        });
        return turned;
    }

    private static void Check(bool ok)
    {
        if (!ok)
        {
            throw new Win32Exception(Marshal.GetLastWin32Error(), "Máy in không nhận lệnh in. Kiểm tra máy in rồi thử lại.");
        }
    }

    [DllImport("comdlg32", EntryPoint = "PrintDlgW", CharSet = CharSet.Unicode)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool PrintDlg(ref PrintDialog options);

    [DllImport("comdlg32")] private static extern int CommDlgExtendedError();
    [DllImport("kernel32")] private static extern IntPtr GlobalFree(IntPtr memory);
    [DllImport("gdi32")] private static extern bool DeleteDC(IntPtr dc);
    [DllImport("gdi32")] private static extern int GetDeviceCaps(IntPtr dc, int index);
    [DllImport("gdi32", EntryPoint = "StartDocW", CharSet = CharSet.Unicode, SetLastError = true)] private static extern int StartDoc(IntPtr dc, ref DocInfo info);
    [DllImport("gdi32", SetLastError = true)] private static extern int StartPage(IntPtr dc);
    [DllImport("gdi32", SetLastError = true)] private static extern int EndPage(IntPtr dc);
    [DllImport("gdi32", SetLastError = true)] private static extern int EndDoc(IntPtr dc);
    [DllImport("gdi32")] private static extern int AbortDoc(IntPtr dc);
    [DllImport("gdi32")] private static extern int SetStretchBltMode(IntPtr dc, int mode);
    [DllImport("gdi32")] private static extern bool SetBrushOrgEx(IntPtr dc, int x, int y, IntPtr old);
    [DllImport("gdi32", SetLastError = true)] private static extern int StretchDIBits(IntPtr dc, int x, int y, int width, int height, int fromX, int fromY, int fromWidth, int fromHeight, int[] bits, ref BitmapHeader info, int usage, int operation);

    // PRINTDLGW (64 bit)
    [StructLayout(LayoutKind.Sequential)]
    private struct PrintDialog
    {
        public int Size;
        public IntPtr Owner;
        public IntPtr DevMode;
        public IntPtr DevNames;
        public IntPtr Dc;
        public int Flags;
        public ushort FromPage;
        public ushort ToPage;
        public ushort MinPage;
        public ushort MaxPage;
        public ushort Copies;
        public IntPtr Instance;
        public IntPtr CustomData;
        public IntPtr PrintHook;
        public IntPtr SetupHook;
        public IntPtr PrintTemplateName;
        public IntPtr SetupTemplateName;
        public IntPtr PrintTemplate;
        public IntPtr SetupTemplate;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct DocInfo
    {
        public int Size;
        [MarshalAs(UnmanagedType.LPWStr)] public string Name;
        [MarshalAs(UnmanagedType.LPWStr)] public string? Output;
        public IntPtr DataType;
        public int Type;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct BitmapHeader
    {
        public int Size;
        public int Width;
        public int Height;
        public short Planes;
        public short BitCount;
        public int Compression;
        public int SizeImage;
        public int XPelsPerMeter;
        public int YPelsPerMeter;
        public int ClrUsed;
        public int ClrImportant;
    }
}
#endif
