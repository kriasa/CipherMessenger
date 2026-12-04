using CommunityToolkit.Mvvm.ComponentModel;
using src.Client.Data;
using src.Client.Navigation;
using src.Client.Network;
using src.Client.Services;

namespace src.Client.ViewModels;

public sealed partial class ShellViewModel : ViewModelBase
{
    private readonly AppIndexStore _index;
    private readonly ServerConnection _connection;
    private readonly SessionState _session;
    private readonly AccountService _account;
    private readonly EventStreamService _events;

    public ShellViewModel(
        NavigationService navigation, AppIndexStore index, ServerConnection connection,
        SessionState session, AccountService account, EventStreamService events)
    {
        Navigation = navigation;
        _index = index;
        _connection = connection;
        _session = session;
        _account = account;
        _events = events;

        _connection.Changed += UpdateStatus;
        _session.Changed += UpdateStatus;
        _events.ConnectionChanged += UpdateStatus;
        _events.SessionExpired += OnSessionExpired;
        UpdateStatus();
    }

    public NavigationService Navigation { get; }

    [ObservableProperty]
    private string _statusText = "";

    public async Task InitializeAsync()
    {
        try
        {
            var saved = _index.GetServerAddress();
            if (saved is not null && ServerConnection.TryNormalize(saved, out var address))
                _connection.Reconfigure(address);
        }
        catch (Exception)
        {
        }

        var restore = RestoreResult.NoSession;
        try { restore = await _account.TryRestoreAsync(); }
        catch (Exception) { }

        switch (restore)
        {
            case RestoreResult.Restored:
                Navigation.NavigateTo<MainViewModel>();
                break;
            case RestoreResult.ServerUnavailable:
                Navigation.NavigateTo<ConnectionViewModel>()
                    .ShowMessage("Сервер недоступен. Проверьте адрес и запуск сервера, затем нажмите «Проверить соединение».",
                        isError: true);
                break;
            default:
                Navigation.NavigateTo<LoginViewModel>();
                break;
        }
    }

    private async void OnSessionExpired()
    {
        try { await _account.ExpireLocalAsync(); }
        catch (Exception) { }

        Navigation.NavigateTo<LoginViewModel>().ShowError("Сессия истекла. Войдите снова.");
    }

    private void UpdateStatus()
    {
        StatusText = _session.IsAuthenticated
            ? $"Сервер: {_connection.Address}   |   Вы: {_session.Login}   |   Связь: {(_events.IsConnected ? "есть" : "нет")}"
            : $"Сервер: {_connection.Address}";
    }
}
