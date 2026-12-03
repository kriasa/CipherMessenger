using CommunityToolkit.Mvvm.Input;
using src.Client.Navigation;
using src.Client.Network;
using src.Client.Services;

namespace src.Client.ViewModels;

public sealed partial class MainViewModel(SessionState session, AccountService auth, NavigationService navigation)
    : ViewModelBase
{
    public string Greeting => $"Здравствуйте, {session.Login}!";

    [RelayCommand]
    private async Task LogoutAsync()
    {
        await auth.LogoutAsync();
        navigation.NavigateTo<LoginViewModel>();
    }
}
