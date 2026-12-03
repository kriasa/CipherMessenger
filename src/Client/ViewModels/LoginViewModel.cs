using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using src.Client.Navigation;
using src.Client.Network;
using src.Client.Services;

namespace src.Client.ViewModels;

public sealed partial class LoginViewModel(AccountService auth, NavigationService navigation) : ViewModelBase
{
    [ObservableProperty]
    private string _login = "";

    [ObservableProperty]
    private string _password = "";

    [ObservableProperty]
    private string _errorMessage = "";

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(SignInCommand))]
    private bool _isBusy;

    private bool CanSignIn() => !IsBusy;

    [RelayCommand(CanExecute = nameof(CanSignIn))]
    private async Task SignInAsync()
    {
        ErrorMessage = "";
        if (string.IsNullOrWhiteSpace(Login) || Password.Length == 0)
        {
            ErrorMessage = "Введите логин и пароль.";
            return;
        }

        IsBusy = true;
        try
        {
            await auth.LoginAsync(Login.Trim(), Password);
            Password = "";
            navigation.NavigateTo<MainViewModel>();
        }
        catch (Exception ex)
        {
            ErrorMessage = GrpcErrorText.Describe(ex);
        }
        finally
        {
            IsBusy = false;
        }
    }

    [RelayCommand]
    private void GoToRegister() => navigation.NavigateTo<RegisterViewModel>();

    [RelayCommand]
    private void GoToServerSettings() => navigation.NavigateTo<ConnectionViewModel>();
}
