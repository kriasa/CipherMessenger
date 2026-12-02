using CommunityToolkit.Mvvm.ComponentModel;
using src.Client.Data;
using src.Client.Navigation;
using src.Client.Network;

namespace src.Client.ViewModels;

public sealed partial class ShellViewModel : ViewModelBase
{
    public const string ServerAddressKey = "server_address";

    private readonly SettingsStore _settings;
    private readonly ServerConnection _connection;
    private readonly SessionState _session;

    public ShellViewModel(
        NavigationService navigation, SettingsStore settings, ServerConnection connection, SessionState session)
    {
        Navigation = navigation;
        _settings = settings;
        _connection = connection;
        _session = session;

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
        Navigation.NavigateTo<ConnectionViewModel>();
    }

    private void UpdateStatus() => StatusText = _session.IsAuthenticated
        ? $"Сервер: {_connection.Address}   |   Вы: {_session.Login}"
        : $"Сервер: {_connection.Address}";
}
