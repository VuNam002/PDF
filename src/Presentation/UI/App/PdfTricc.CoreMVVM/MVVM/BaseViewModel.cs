namespace PdfTricc.CoreMVVM;

public abstract partial class BaseViewModel(IAppNavigator appNavigator) : ObservableObject
{
    [ObservableProperty]
    private string _title = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsNotBusy))]
    private bool _isBusy;

    public bool IsNotBusy => !IsBusy;

    protected IAppNavigator AppNavigator { get; } = appNavigator;

    /// <summary>Thông báo nổi: <c>Toast.Success("Tiêu đề", "Mô tả")</c>, tương tự Error/Warning/Info.</summary>
    protected IToastService Toast => AppNavigator.Toast;

    public virtual Task OnAppearingAsync()
    {
        Log.Information("{ViewModel}.{Method}", GetType().Name, nameof(OnAppearingAsync));
        return Task.CompletedTask;
    }

    public virtual Task OnDisappearingAsync()
    {
        Log.Information("{ViewModel}.{Method}", GetType().Name, nameof(OnDisappearingAsync));
        return Task.CompletedTask;
    }

    [RelayCommand]
    protected virtual Task BackAsync() => AppNavigator.GoBackAsync();

    protected async Task RunBusyAsync(Func<Task> action, string errorMessage)
    {
        if (IsBusy)
        {
            return;
        }

        try
        {
            IsBusy = true;
            await action();
        }
        catch (Exception ex)
        {
            Log.Error(ex, "{ViewModel}: {Message}", GetType().Name, errorMessage);
            Toast.Error(errorMessage, ex.Message);
        }
        finally
        {
            IsBusy = false;
        }
    }
}
