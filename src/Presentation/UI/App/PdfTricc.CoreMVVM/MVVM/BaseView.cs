namespace PdfTricc.CoreMVVM;

public abstract class BaseView : ContentView
{
    protected BaseView()
    {
        Loaded += (_, _) =>
        {
            if (BindingContext is BaseViewModel vm)
            {
                vm.OnAppearingAsync().FireAndForget();
            }
        };
        Unloaded += (_, _) =>
        {
            if (BindingContext is BaseViewModel vm)
            {
                vm.OnDisappearingAsync().FireAndForget();
            }
        };
    }
}
