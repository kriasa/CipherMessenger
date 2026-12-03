using CommunityToolkit.Mvvm.ComponentModel;
using src.Client.Data;
using src.Client.Navigation;
using src.Client.Network;
using src.Client.Services;

namespace src.Client.ViewModels;

public sealed partial class ShellViewModel : ViewModelBase
{
    public const string ServerAddressKey = "server_address";

    private readonly SettingsStore _settings;
    private readonly ServerConnection _connection;
    private readonly SessionState _session;
    private readonly AccountService _auth;

    public ShellViewModel(
        NavigationService navigation, SettingsStore settings, ServerConnection connection,
        SessionState session, AccountService auth)
    {
        Navigation = navigation;
        _settings = settings;
        _connection = connection;
        _session = session;
        _auth = auth;

        _connection.Changed += UpdateStatus;
        _session.Changed += UpdateStatus;
        UpdateStatus();
    }

    public NavigationService Navigation { get; }

    [ObservableProperty]
    private string _statusText = "";
    public async Task InitializeAsync()
    {
        try
        {
            var saved = await _settings.GetAsync(ServerAddressKey);
            if (saved is not null && ServerConnection.TryNormalize(saved, out var address))
                _connection.Reconfigure(address);
        }
        catch (Exception)
        {
        }

        var restore = RestoreResult.NoSession;
        try { restore = await _auth.TryRestoreAsync(); }
        catch (Exception) {}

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

    private void UpdateStatus() => StatusText = _session.IsAuthenticated
        ? $"Сервер: {_connection.Address}   |   Вы: {_session.Login}"
        : $"Сервер: {_connection.Address}";
}
