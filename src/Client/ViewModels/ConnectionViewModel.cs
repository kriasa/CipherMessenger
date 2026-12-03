using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using src.Client.Data;
using src.Client.Navigation;
using src.Client.Network;
using src.Contracts;

namespace src.Client.ViewModels;

public sealed partial class ConnectionViewModel : ViewModelBase
{
    private readonly ServerConnection _connection;
    private readonly SettingsStore _settings;
    private readonly NavigationService _navigation;
    private readonly SessionState _session;

    public ConnectionViewModel(
        ServerConnection connection, SettingsStore settings, NavigationService navigation, SessionState session)
    {
        _connection = connection;
        _settings = settings;
        _navigation = navigation;
        _session = session;
        _serverAddress = connection.Address;
    }

    [ObservableProperty]
    private string _serverAddress;

    [ObservableProperty]
    private string _statusMessage = "";

    [ObservableProperty]
    private bool _isError;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(CheckCommand))]
    private bool _isBusy;

    private bool CanCheck() => !IsBusy;
    public void ShowMessage(string message, bool isError)
    {
        StatusMessage = message;
        IsError = isError;
    }

    [RelayCommand(CanExecute = nameof(CanCheck))]
    private async Task CheckAsync()
    {
        if (!ServerConnection.TryNormalize(ServerAddress, out var address))
        {
            ShowMessage("Введите адрес вида http://127.0.0.1:5000", isError: true);
            return;
        }

        IsBusy = true;
        try
        {
            ServerAddress = address;
            if (address != _connection.Address)
            {
                _session.Clear();
                _connection.Reconfigure(address);
            }

            var info = await _connection.Client<ServerInfoService.ServerInfoServiceClient>()
                .GetInfoAsync(new GetInfoRequest(), deadline: DateTime.UtcNow.AddSeconds(5));

            await _settings.SetAsync(ShellViewModel.ServerAddressKey, address);

            ShowMessage(info.DatabaseAvailable
                    ? $"Сервер доступен, версия {info.Version}. База данных на сервере работает."
                    : $"Сервер доступен, версия {info.Version}, но его база данных недоступна.",
                isError: !info.DatabaseAvailable);
        }
        catch (Exception ex)
        {
            ShowMessage(GrpcErrorText.Describe(ex), isError: true);
        }
        finally
        {
            IsBusy = false;
        }
    }

    [RelayCommand]
    private void Continue()
    {
        if (_session.IsAuthenticated) _navigation.NavigateTo<MainViewModel>();
        else _navigation.NavigateTo<LoginViewModel>();
    }
}
