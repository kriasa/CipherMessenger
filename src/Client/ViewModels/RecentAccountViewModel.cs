using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using src.Client.Services;

namespace src.Client.ViewModels;

public sealed partial class RecentAccountViewModel(RecentAccount account, LoginViewModel owner) : ObservableObject
{
    public string Login => account.Login;

    public string Status => account.InUse ? "открыт в другом окне"
        : account.HasSession ? "вход сохранён"
        : "нужен пароль";

    public string ActionText => account.HasSession ? "Открыть" : "Ввести пароль";

    private bool CanOpen() => !account.InUse;

    [RelayCommand(CanExecute = nameof(CanOpen))]
    private Task OpenAsync() => owner.OpenRecentAsync(account);
}
