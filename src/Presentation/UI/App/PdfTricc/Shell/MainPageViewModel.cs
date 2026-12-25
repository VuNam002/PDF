namespace PdfTricc;

public sealed class MainPageViewModel : BaseViewModel
{
    public MainPageViewModel(IAppNavigator appNavigator)
        : base(appNavigator)
    {
        Title = AppConstants.AppName;
    }
}
