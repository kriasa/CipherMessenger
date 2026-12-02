using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using src.Client.Data;
using src.Client.Network;
using src.Contracts;

namespace src.Client.ViewModels;

public sealed partial class ConnectionViewModel : ViewModelBase
{
    private readonly ServerConnection _connection;
    private readonly SettingsStore _settings;

    public ConnectionViewModel(ServerConnection connection, SettingsStore settings)
    {
        _connection = connection;
        _settings = settings;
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

    [RelayCommand(CanExecute = nameof(CanCheck))]
    private async Task CheckAsync()
    {
        if (!ServerConnection.TryNormalize(ServerAddress, out var address))
        {
            Show("Введите адрес вида http://127.0.0.1:5000", isError: true);
            return;
        }

        IsBusy = true;
        try
        {
            ServerAddress = address;
            _connection.Reconfigure(address);

            var info = await _connection.Client<ServerInfoService.ServerInfoServiceClient>()
                .GetInfoAsync(new GetInfoRequest(), deadline: DateTime.UtcNow.AddSeconds(5));

            await _settings.SetAsync(ShellViewModel.ServerAddressKey, address);

            Show(info.DatabaseAvailable
                    ? $"Сервер доступен, версия {info.Version}. База данных на сервере работает."
                    : $"Сервер доступен, версия {info.Version}, но его база данных недоступна.",
                isError: !info.DatabaseAvailable);
        }
        catch (Exception ex)
        {
            Show(GrpcErrorText.Describe(ex), isError: true);
        }
        finally
        {
            IsBusy = false;
        }
    }

    private void Show(string message, bool isError)
    {
        StatusMessage = message;
        IsError = isError;
    }
}
