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
    }

    public ObservableCollection<string> Suggestions { get; } = [];

    [ObservableProperty]
    private bool _isSuggestOpen;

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

    partial void OnLoginChanged(string value)
    {
        if (IsSuggestOpen) RefreshSuggestions();
    }

    public void OpenSuggestions()
    {
        RefreshSuggestions();
        IsSuggestOpen = Suggestions.Count > 0;
    }

    public void PickSuggestion(string login)
    {
        Login = login;
        IsSuggestOpen = false;
    }

    private void RefreshSuggestions()
    {
        var typed = Login.Trim();

        var matches = _auth.GetRecentAccounts()
            .Select(a => a.Login)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .Where(l => typed.Length == 0 || l.Contains(typed, StringComparison.OrdinalIgnoreCase))
            .Where(l => !l.Equals(typed, StringComparison.OrdinalIgnoreCase))
            .ToList();

        Suggestions.Clear();
        foreach (var login in matches) Suggestions.Add(login);

        if (Suggestions.Count == 0) IsSuggestOpen = false;
    }
}
