using CommunityToolkit.Mvvm.ComponentModel;
using Microsoft.Extensions.DependencyInjection;
using src.Client.ViewModels;

namespace src.Client.Navigation;

public sealed partial class NavigationService(IServiceProvider services) : ObservableObject
{
    [ObservableProperty]
    private ViewModelBase? _currentPage;

    public TViewModel NavigateTo<TViewModel>() where TViewModel : ViewModelBase
    {
        var previous = CurrentPage;
        var page = services.GetRequiredService<TViewModel>();
        CurrentPage = page;
        (previous as IDisposable)?.Dispose();
        return page;
    }
    public TViewModel NavigateWith<TViewModel>(params object[] arguments) where TViewModel : ViewModelBase
    {
        var previous = CurrentPage;
        var page = ActivatorUtilities.CreateInstance<TViewModel>(services, arguments);
        CurrentPage = page;
        (previous as IDisposable)?.Dispose();
        return page;
    }
}
