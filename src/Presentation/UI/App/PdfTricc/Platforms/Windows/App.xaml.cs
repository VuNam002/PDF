using System.Runtime.InteropServices;
using Microsoft.UI.Xaml;

namespace PdfTricc.WinUI;

public partial class App : MauiWinUIApplication
{
    public App()
    {
        // Không có mã riêng thì taskbar nhận app theo đường dẫn file .exe và có lúc giữ mãi biểu tượng trống. Phải gọi trước khi có cửa sổ.
        _ = SetCurrentProcessExplicitAppUserModelID(AppConstants.TaskbarId);
        InitializeComponent();
        UiErrors.Install();
        UnhandledException += OnUnhandledException;
        AppDomain.CurrentDomain.UnhandledException += (_, e) =>
            Serilog.Log.Fatal(e.ExceptionObject as Exception, "AppDomain unhandled exception");
        TaskScheduler.UnobservedTaskException += (_, e) =>
            Serilog.Log.Error(e.Exception, "Unobserved task exception");
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern int SetCurrentProcessExplicitAppUserModelID(string id);

    protected override MauiApp CreateMauiApp() => MauiProgram.CreateMauiApp();

    private static void OnUnhandledException(object sender, Microsoft.UI.Xaml.UnhandledExceptionEventArgs e)
    {
        e.Handled = UiErrors.Handle(e.Exception, e.Message);
        if (!e.Handled)
        {
            Serilog.Log.CloseAndFlush();
        }
    }
}
