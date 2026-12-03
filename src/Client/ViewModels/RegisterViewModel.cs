using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using src.Client.Navigation;
using src.Client.Network;
using src.Client.Services;

namespace src.Client.ViewModels;

public sealed partial class RegisterViewModel(AccountService auth, NavigationService navigation) : ViewModelBase
{
    [ObservableProperty]
    private string _login = "";

    [ObservableProperty]
    private string _password = "";

    [ObservableProperty]
    private string _confirmPassword = "";

    [ObservableProperty]
    private string _errorMessage = "";

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(RegisterCommand))]
    private bool _isBusy;

    private bool CanRegister() => !IsBusy;

    [RelayCommand(CanExecute = nameof(CanRegister))]
    private async Task RegisterAsync()
    {
        var login = Login.Trim();
        var problem = CredentialRules.ValidateLogin(login) ?? CredentialRules.ValidatePassword(Password);
        if (problem is null && Password != ConfirmPassword) problem = "Пароли не совпадают.";

        ErrorMessage = problem ?? "";
        if (problem is not null) return;

        IsBusy = true;
        try
        {
            await auth.RegisterAsync(login, Password);
            Password = ConfirmPassword = "";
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
    private void Back() => navigation.NavigateTo<LoginViewModel>();
}
