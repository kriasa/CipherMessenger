using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using src.Client.Navigation;
using src.Client.Network;
using src.Client.Services;

namespace src.Client.ViewModels;

public sealed partial class LoginViewModel : ViewModelBase
{
    private readonly AccountService _auth;
    private readonly NavigationService _navigation;

    public LoginViewModel(AccountService auth, NavigationService navigation)
    {
        _auth = auth;
        _navigation = navigation;
        LoadRecents();
    }

    public ObservableCollection<RecentAccountViewModel> RecentAccounts { get; } = [];

    [ObservableProperty]
    private bool _hasRecent;

    [ObservableProperty]
    private string _login = "";

    [ObservableProperty]
    private string _password = "";

    [ObservableProperty]
    private string _errorMessage = "";

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(SignInCommand))]
    private bool _isBusy;

    public void ShowError(string message) => ErrorMessage = message;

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
            await _auth.LoginAsync(Login.Trim(), Password);
            Password = "";
            _navigation.NavigateTo<MainViewModel>();
        }
        catch (Exception ex)
        {
            ErrorMessage = GrpcErrorText.Describe(ex);
            LoadRecents();
        }
        finally
        {
            IsBusy = false;
        }
    }

    internal async Task OpenRecentAsync(RecentAccount account)
    {
        ErrorMessage = "";

        if (!account.HasSession)
        {
            Login = account.Login;
            return;
        }

        IsBusy = true;
        try
        {
            switch (await _auth.ResumeAsync(account.UserId))
            {
                case RestoreResult.Restored:
                    _navigation.NavigateTo<MainViewModel>();
                    return;
                case RestoreResult.InUse:
                    ErrorMessage = "Этот аккаунт уже открыт в другом окне приложения.";
                    break;
                case RestoreResult.ServerUnavailable:
                    ErrorMessage = "Сервер недоступен. Проверьте адрес и что сервер запущен.";
                    break;
                default:
                    Login = account.Login;
                    ErrorMessage = "Сохранённый вход недействителен. Введите пароль.";
                    break;
            }

            LoadRecents();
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
    private void GoToRegister() => _navigation.NavigateTo<RegisterViewModel>();

    [RelayCommand]
    private void GoToServerSettings() => _navigation.NavigateTo<ConnectionViewModel>();

    private void LoadRecents()
    {
        RecentAccounts.Clear();
        foreach (var account in _auth.GetRecentAccounts())
            RecentAccounts.Add(new RecentAccountViewModel(account, this));

        HasRecent = RecentAccounts.Count > 0;
    }
}
