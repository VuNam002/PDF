using PdfTricc.UI.Controls;

namespace PdfTricc;

public partial class MainPage : ContentPage
{
    private bool _started;

    /// <summary>Vùng trống ở mép trên dùng để kéo cửa sổ khi nội dung tràn lên thanh tiêu đề.</summary>
    public View TitleDragArea => DragArea;

    public AppTabs Tabs { get; }

    public MainPage(MainPageViewModel viewModel, AppTabs tabs)
    {
        InitializeComponent();
        BindingContext = viewModel;
        Tabs = tabs;
        var strip = new TabStrip(tabs);
        strip.UsedChanged += (_, _) => DragArea.Margin = new Thickness(strip.Used, 0, 0, 0);
        Root.Children.Insert(0, strip);
        tabs.Changed += (_, _) => ShowActive();

        Loaded += (_, _) =>
        {
            if (_started)
            {
                return;
            }

            _started = true;
            tabs.OpenPageAsync(RouteNames.Home).FireAndForget();
            Dispatcher.Dispatch(() => tabs.RecoverAsync().FireAndForget());
        };
    }

    /// <summary>Màn chỉnh sửa PDF nếu đang hiện, để phím tắt toàn cửa sổ gọi tới.</summary>
    public EditorPageViewModel? Editor => Tabs.Active?.Editor;

    /// <summary>Tài liệu Word nếu đang hiện.</summary>
    public WordPageViewModel? Word => Tabs.Active?.Word;

    /// <summary>Trang chủ nếu đang hiện.</summary>
    public HomePageViewModel? Home => (Tabs.Active?.View as HomePage)?.ViewModel;

    // Màn của các tab khác chỉ ẩn đi chứ không gỡ ra: quay lại thì vẫn đúng chỗ đang đọc và hiện ngay.
    private void ShowActive()
    {
        ExcelFinder.Close();
        foreach (var view in ContentHost.Children.OfType<View>().Where(v => !Tabs.Items.Any(t => t.Host == v)).ToList())
        {
            ContentHost.Children.Remove(view);
        }

        foreach (var tab in Tabs.Items)
        {
            tab.Host.IsVisible = tab.IsActive;
            if (!ContentHost.Children.Contains(tab.Host))
            {
                ContentHost.Children.Add(tab.Host);
            }
        }
    }
}
