using System.Runtime.InteropServices;
using Microsoft.UI.Dispatching;
using PdfTricc.Infrastructure.Ai.Bridge;

namespace PdfTricc.WinUI;

/// <summary>Điểm khởi động. Bình thường mở cửa sổ như bản WinUI tự sinh; có tham số --mcp thì chỉ làm máy chủ MCP cho AI, không có cửa sổ.</summary>
public static class Program
{
    [DllImport("Microsoft.ui.xaml.dll")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.SafeDirectories)]
    private static extern void XamlCheckProcessRequirements();

    [STAThread]
    private static void Main(string[] args)
    {
        if (args is [McpStdioServer.Argument, ..])
        {
            McpStdioServer.RunAsync().GetAwaiter().GetResult();
            return;
        }

        XamlCheckProcessRequirements();
        WinRT.ComWrappersSupport.InitializeComWrappers();
        Microsoft.UI.Xaml.Application.Start(start =>
        {
            SynchronizationContext.SetSynchronizationContext(new DispatcherQueueSynchronizationContext(DispatcherQueue.GetForCurrentThread()));
            _ = new App();
        });
    }
}
