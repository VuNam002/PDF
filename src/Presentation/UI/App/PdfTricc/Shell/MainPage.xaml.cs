using PdfTricc.UI.Controls;
using PdfTricc.UI.Themes;

namespace PdfTricc;

public partial class MainPage : ContentPage, INavigationHost
{
    private readonly AppNavigator _navigator;
    private View? _titleRow;
    private bool _started;

    /// <summary>Vùng trống ở mép trên dùng để kéo cửa sổ khi nội dung tràn lên thanh tiêu đề.</summary>
    public View TitleDragArea => DragArea;

    public MainPage(MainPageViewModel viewModel, AppNavigator navigator, EditorPageViewModel editor)
    {
        InitializeComponent();
        BindingContext = viewModel;
        _navigator = navigator;
        navigator.Attach(this);
        ApplyLogo();
        if (Microsoft.Maui.Controls.Application.Current is { } app)
        {
            app.RequestedThemeChanged += (_, _) => ApplyLogo();
        }

        Sidebar.ItemInvoked += (_, item) =>
        {
            navigator.NavigateAsync(item.Route).FireAndForget();
        };
        Loaded += (_, _) =>
        {
            if (_started)
            {
                return;
            }

            _started = true;
            navigator.NavigateAsync(RouteNames.Home).FireAndForget();
            Dispatcher.Dispatch(() => editor.RecoverAsync().FireAndForget());
        };
    }

    /// <summary>Logo đổi theo giao diện: bản màu đậm cho nền sáng, bản màu sáng hơn cho nền tối.</summary>
    private void ApplyLogo() =>
        Logo.Source = ImageSource.FromFile(ShadTheme.IsDark ? "tricc_logo_dark.png" : "tricc_logo.png");

    /// <summary>Màn chỉnh sửa PDF nếu đang hiện, để phím tắt toàn cửa sổ gọi tới.</summary>
    public EditorPageViewModel? Editor => (ContentHost.Content as EditorPage)?.ViewModel;

    /// <summary>Trang chủ nếu đang hiện.</summary>
    public HomePageViewModel? Home => (ContentHost.Content as HomePage)?.ViewModel;

    /// <summary>Bấm logo ở đầu thanh bên thì về trang chủ.</summary>
    private void OnHeaderTapped(object? sender, TappedEventArgs e) =>
        _navigator.NavigateAsync(RouteNames.Home).FireAndForget();

    public void Show(string route, string title, View view)
    {
        ExcelFinder.Close();
        SidebarHost.IsVisible = view is not HomePage;
        ContentHost.Content = view;
        Sidebar.SelectedItem = Sidebar.Find(route);
        if (view is EditorPage editor && _titleRow is null)
        {
            _titleRow = editor.TitleRow;
            _titleRow.SizeChanged += (_, _) => PlaceDragArea();
        }

        PlaceDragArea();
    }

    // Hàng thẻ nằm ngang với ba nút của cửa sổ, nên vùng kéo chỉ bắt đầu sau thẻ cuối cùng.
    private void PlaceDragArea()
    {
        var used = (ContentHost.Content is EditorPage) && _titleRow is not null ? Math.Max(0, _titleRow.Width) : 0;
        DragArea.Margin = new Thickness(used, 0, 0, 0);
    }
}
