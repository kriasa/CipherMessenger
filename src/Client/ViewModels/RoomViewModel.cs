using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using src.Client.Navigation;
using src.Client.Network;
using src.Client.Services;
using src.Contracts;

namespace src.Client.ViewModels;

public sealed partial class RoomViewModel : ViewModelBase, IDisposable
{
    private readonly Guid _roomId;
    private readonly RoomBook _rooms;
    private readonly KeyExchangeService _keys;
    private readonly EventStreamService _events;
    private readonly NavigationService _navigation;
    private readonly CancellationTokenSource _cts = new();

    private bool _refreshing;
    private bool _refreshAgain;

    public RoomViewModel(
        Guid roomId, RoomBook rooms, KeyExchangeService keys, EventStreamService events, NavigationService navigation)
    {
        _roomId = roomId;
        _rooms = rooms;
        _keys = keys;
        _events = events;
        _navigation = navigation;

        _events.EventReceived += OnEvent;
        _ = InitializeAsync();
    }

    [ObservableProperty] private string _title = "Комната";
    [ObservableProperty] private string _cipherText = "";
    [ObservableProperty] private string _peerText = "";
    [ObservableProperty] private string _keyText = "Подключение…";
    [ObservableProperty] private bool _isKeyReady;
    [ObservableProperty] private bool _isKeyProblem;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(RestartKeyCommand))]
    [NotifyCanExecuteChangedFor(nameof(CloseRoomCommand))]
    private bool _isClosed;

    [ObservableProperty] private string _message = "";
    [ObservableProperty] private bool _isError;

    private async Task InitializeAsync()
    {
        try
        {
            await _rooms.JoinAsync(_roomId, _cts.Token);
            await RefreshAsync();
        }
        catch (Exception ex)
        {
            if (!_cts.IsCancellationRequested) Show(GrpcErrorText.Describe(ex), isError: true);
        }
    }

    private async Task RefreshAsync()
    {
        if (_refreshing)
        {
            _refreshAgain = true;
            return;
        }

        _refreshing = true;
        try
        {
            do
            {
                _refreshAgain = false;
                var room = await _rooms.GetAsync(_roomId, _cts.Token);
                ShowRoom(room);

                var result = await _keys.SyncAsync(room, _cts.Token);
                ShowRoom(result.Room);
                ShowKey(result);
            } while (_refreshAgain && !_cts.IsCancellationRequested);
        }
        catch (Exception ex)
        {
            if (!_cts.IsCancellationRequested) Show(GrpcErrorText.Describe(ex), isError: true);
        }
        finally
        {
            _refreshing = false;
        }
    }

    private void ShowRoom(RoomInfo room)
    {
        Title = $"Чат с {room.Peer.Login}";
        CipherText = CipherDescription.Describe(room.Cipher);
        PeerText = room.Peer.Connected ? "Собеседник в сети" : "Собеседник не в комнате";
        IsClosed = room.State != RoomState.Open;
    }

    private void ShowKey(KeySyncResult result)
    {
        KeyText = result.Text;
        IsKeyReady = result.IsReady;
        IsKeyProblem = result.Status is KeyStatus.Lost or KeyStatus.Invalid;
    }

    private void OnEvent(ServerEvent e)
    {
        if (e.Type == EventType.Subscribed)
        {
            _ = RefreshAsync();
            return;
        }

        if (e.RoomId != _roomId.ToString()) return;

        switch (e.Type)
        {
            case EventType.RoomClosed:
                _keys.Forget(_roomId);
                IsClosed = true;
                IsKeyReady = false;
                KeyText = "Комната закрыта.";
                Show("Собеседник закрыл комнату.", isError: false);
                break;
            case EventType.PeerJoined:
            case EventType.PeerLeft:
            case EventType.PeerDhPublic:
            case EventType.KeyExchangeRestarted:
                _ = RefreshAsync();
                break;
        }
    }

    private bool CanAct() => !IsClosed;

    [RelayCommand(CanExecute = nameof(CanAct))]
    private async Task RestartKeyAsync()
    {
        try
        {
            Message = "";
            await _rooms.RestartKeyExchangeAsync(_roomId, _cts.Token);
            await RefreshAsync();
        }
        catch (Exception ex)
        {
            Show(GrpcErrorText.Describe(ex), isError: true);
        }
    }

    [RelayCommand(CanExecute = nameof(CanAct))]
    private async Task CloseRoomAsync()
    {
        try
        {
            await _rooms.CloseAsync(_roomId);
            _keys.Forget(_roomId);
            _navigation.NavigateTo<MainViewModel>();
        }
        catch (Exception ex)
        {
            Show(GrpcErrorText.Describe(ex), isError: true);
        }
    }

    [RelayCommand]
    private void Back() => _navigation.NavigateTo<MainViewModel>();

    private void Show(string text, bool isError)
    {
        Message = text;
        IsError = isError;
    }

    public void Dispose()
    {
        _events.EventReceived -= OnEvent;
        _cts.Cancel();

        if (!IsClosed) _ = LeaveQuietlyAsync(_rooms, _roomId);
    }

    private static async Task LeaveQuietlyAsync(RoomBook rooms, Guid roomId)
    {
        try { await rooms.LeaveAsync(roomId); }
        catch (Exception) { }
    }
}
