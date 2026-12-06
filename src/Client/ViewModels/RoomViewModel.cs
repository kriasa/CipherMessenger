using System.Collections.ObjectModel;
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
    private readonly ConversationFactory _conversations;
    private readonly CancellationTokenSource _cts = new();

    private RoomConversation? _conversation;
    private uint _epoch;
    private bool _refreshing;
    private bool _refreshAgain;

    public RoomViewModel(
        Guid roomId, RoomBook rooms, KeyExchangeService keys, EventStreamService events,
        NavigationService navigation, ConversationFactory conversations)
    {
        _roomId = roomId;
        _rooms = rooms;
        _keys = keys;
        _events = events;
        _navigation = navigation;
        _conversations = conversations;

        _events.EventReceived += OnEvent;
        _ = InitializeAsync();
    }

    public ObservableCollection<ChatMessageViewModel> Messages { get; } = [];

    [ObservableProperty] private string _title = "Комната";
    [ObservableProperty] private string _cipherText = "";
    [ObservableProperty] private string _peerText = "";
    [ObservableProperty] private string _keyText = "Подключение…";
    [ObservableProperty] private string _linkText = "";
    [ObservableProperty] private bool _isKeyProblem;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(SendCommand))]
    private bool _isKeyReady;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(RestartKeyCommand))]
    [NotifyCanExecuteChangedFor(nameof(CloseRoomCommand))]
    [NotifyCanExecuteChangedFor(nameof(SendCommand))]
    private bool _isClosed;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(SendCommand))]
    private string _draft = "";

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(SendCommand))]
    private bool _isSending;

    [ObservableProperty] private string _message = "";
    [ObservableProperty] private bool _isError;

    private async Task InitializeAsync()
    {
        try
        {
            var room = await _rooms.JoinAsync(_roomId, _cts.Token);
            ShowRoom(room);

            var conversation = _conversations.Create(_roomId, room.Cipher);
            if (_cts.IsCancellationRequested)
            {
                conversation.Dispose();
                return;
            }

            conversation.MessageAdded += OnMessageAdded;
            conversation.LinkChanged += OnLinkChanged;
            conversation.Closed += OnConversationClosed;
            _conversation = conversation;

            foreach (var old in await conversation.LoadHistoryAsync(_cts.Token))
                Messages.Add(new ChatMessageViewModel(old));

            conversation.Start();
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

                if (result.IsReady && _conversation is not null)
                    await _conversation.NotifyKeyReadyAsync(result.Room.KeyEpoch);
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
        _epoch = room.KeyEpoch;
    }

    private void ShowKey(KeySyncResult result)
    {
        KeyText = result.Text;
        IsKeyReady = result.IsReady;
        IsKeyProblem = result.Status is KeyStatus.Lost or KeyStatus.Invalid;
    }

    private void OnMessageAdded(ChatMessage message) => Messages.Add(new ChatMessageViewModel(message));

    private void OnLinkChanged(bool connected)
        => LinkText = connected ? "" : "Нет связи с сервером, переподключение…";

    private void OnConversationClosed(string reason) => MarkClosed(reason);

    private void MarkClosed(string reason)
    {
        _keys.Forget(_roomId);
        IsClosed = true;
        IsKeyReady = false;
        KeyText = "Комната закрыта.";
        Show(reason, isError: false);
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
                MarkClosed("Собеседник закрыл комнату.");
                break;
            case EventType.PeerJoined:
            case EventType.PeerLeft:
            case EventType.PeerDhPublic:
            case EventType.KeyExchangeRestarted:
                _ = RefreshAsync();
                break;
        }
    }

    private bool CanSend() => IsKeyReady && !IsClosed && !IsSending && !string.IsNullOrWhiteSpace(Draft);

    [RelayCommand(CanExecute = nameof(CanSend))]
    private async Task SendAsync()
    {
        if (_conversation is null) return;

        IsSending = true;
        try
        {
            await _conversation.SendTextAsync(_epoch, Draft.Trim());
            Draft = "";
            Message = "";
        }
        catch (Exception ex)
        {
            Show(GrpcErrorText.Describe(ex), isError: true);
        }
        finally
        {
            IsSending = false;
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
        _conversation?.Dispose();

        if (!IsClosed) _ = LeaveQuietlyAsync(_rooms, _roomId);
    }

    private static async Task LeaveQuietlyAsync(RoomBook rooms, Guid roomId)
    {
        try { await rooms.LeaveAsync(roomId); }
        catch (Exception) { }
    }
}
