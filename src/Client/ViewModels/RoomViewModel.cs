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
    private readonly FileDialogService _dialogs;
    private readonly CancellationTokenSource _cts = new();

    private RoomConversation? _conversation;
    private uint _epoch;
    private bool _refreshing;
    private bool _refreshAgain;

    public RoomViewModel(
        Guid roomId, RoomBook rooms, KeyExchangeService keys, EventStreamService events,
        NavigationService navigation, ConversationFactory conversations, FileDialogService dialogs)
    {
        _roomId = roomId;
        _rooms = rooms;
        _keys = keys;
        _events = events;
        _navigation = navigation;
        _conversations = conversations;
        _dialogs = dialogs;

        _events.EventReceived += OnEvent;
        _ = InitializeAsync();
    }

    public ObservableCollection<ChatMessageViewModel> Messages { get; } = [];

    private DateTime? _oldestLocal;

    [ObservableProperty] private bool _hasOlder;

    [RelayCommand]
    private async Task LoadOlderAsync()
    {
        if (_conversation is null || _oldestLocal is null) return;

        try
        {
            var page = await _conversation.LoadHistoryAsync(_oldestLocal, ct: _cts.Token);
            HasOlder = page.Count == RoomConversation.HistoryPageSize;
            if (page.Count == 0) return;

            _oldestLocal = page[0].SentAtLocal;
            for (var i = 0; i < page.Count; i++)
                Messages.Insert(i, new ChatMessageViewModel(page[i], SaveCopyAsync, RetryAsync));
        }
        catch (Exception ex)
        {
            if (!_cts.IsCancellationRequested) Show(GrpcErrorText.Describe(ex), isError: true);
        }
    }

    [ObservableProperty] private string _title = "Комната";
    [ObservableProperty] private string _peerLogin = "";
    [ObservableProperty] private string _peerInitial = "?";
    [ObservableProperty] private bool _peerOnline;

    public Avalonia.Media.Imaging.Bitmap? Icon => Infrastructure.AppIcons.Chat;
    public bool HasIcon => Icon is not null;
    [ObservableProperty] private string _cipherText = "";
    [ObservableProperty] private string _peerText = "";
    [ObservableProperty] private string _keyText = "Подключение…";
    [ObservableProperty] private string _linkText = "";
    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(RestartKeyCommand))]
    private bool _isKeyProblem;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(SendCommand))]
    [NotifyCanExecuteChangedFor(nameof(AttachFileCommand))]
    [NotifyCanExecuteChangedFor(nameof(RestartKeyCommand))]
    private bool _isKeyReady;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(RestartKeyCommand))]
    [NotifyCanExecuteChangedFor(nameof(CloseRoomCommand))]
    [NotifyCanExecuteChangedFor(nameof(SendCommand))]
    [NotifyCanExecuteChangedFor(nameof(AttachFileCommand))]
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

            await _keys.LoadAsync(_roomId, _cts.Token);

            var page = await conversation.LoadHistoryAsync(ct: _cts.Token);
            foreach (var old in page)
                Messages.Add(new ChatMessageViewModel(old, SaveCopyAsync, RetryAsync));

            _oldestLocal = page.Count > 0 ? page[0].SentAtLocal : null;
            HasOlder = page.Count == RoomConversation.HistoryPageSize;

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

                if (_conversation is not null)
                    await _conversation.ProcessPendingAsync(result.Room.KeyEpoch);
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
        PeerLogin = room.Peer.Login;
        PeerInitial = room.Peer.Login.Length > 0 ? room.Peer.Login[..1].ToUpperInvariant() : "?";
        PeerOnline = room.Peer.Connected;
        CipherText = CipherDescription.Describe(room.Cipher);
        PeerText = room.Peer.Connected ? "Собеседник в сети" : "Собеседник не в комнате";
        IsClosed = room.State != RoomState.Open;
        _epoch = room.KeyEpoch;
    }

    private void ShowKey(KeySyncResult result)
    {
        KeyText = result.Text;
        IsKeyReady = result.IsReady;
        IsKeyProblem = result.Status == KeyStatus.Invalid;
    }

    private void OnMessageAdded(ChatMessage message) => Messages.Add(new ChatMessageViewModel(message, SaveCopyAsync, RetryAsync));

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

        var text = Draft;
        var parts = RoomConversation.SplitText(text);
        var sentChars = 0;

        try
        {
            for (var i = 0; i < parts.Count; i++)
            {
                if (parts.Count > 1) Show($"Отправка длинного текста: часть {i + 1} из {parts.Count}…", isError: false);

                await _conversation.SendTextAsync(_epoch, parts[i]);
                sentChars += parts[i].Length;
            }

            Draft = "";
            Message = "";
        }
        catch (Exception ex)
        {
            if (sentChars > 0) Draft = text[sentChars..];
            Show(GrpcErrorText.Describe(ex) + (sentChars > 0
                ? " Часть текста уже отправлена, остаток оставлен в поле ввода."
                : ""), isError: true);
        }
        finally
        {
            IsSending = false;
        }
    }

    private bool CanAttach() => IsKeyReady && !IsClosed;

    [RelayCommand(CanExecute = nameof(CanAttach))]
    private async Task AttachFileAsync()
    {
        if (_conversation is null) return;

        try
        {
            var path = await _dialogs.PickFileAsync();
            if (path is null) return;

            _conversation.StartSendFile(path, _epoch);
            Message = "";
        }
        catch (Exception ex)
        {
            Show(ex is InvalidOperationException or IOException
                ? ex.Message
                : "Не удалось выбрать или открыть файл: " + ex.Message, isError: true);
        }
    }

    private async Task SaveCopyAsync(FileTransfer transfer)
    {
        if (transfer.LocalPath is null) return;

        try
        {
            var destination = await _dialogs.PickSavePathAsync(transfer.FileName);
            if (destination is null) return;

            var source = transfer.LocalPath;
            await Task.Run(() => File.Copy(source, destination, overwrite: true));
            Show($"Копия сохранена: {destination}", isError: false);
        }
        catch (Exception ex)
        {
            Show($"Не удалось сохранить копию: {ex.Message}. Исходный файл лежит здесь: {transfer.LocalPath}", isError: true);
        }
    }

    private async Task RetryAsync(ChatMessageViewModel item)
    {
        if (_conversation is null || item.Transfer is not { CanRetry: true } transfer) return;

        if (!IsKeyReady || IsClosed)
        {
            Show("Повторить отправку можно, когда ключ согласован.", isError: true);
            return;
        }

        try
        {
            var path = transfer.SourcePath!;
            await _conversation.ForgetInterruptedAsync(transfer.MessageId);
            Messages.Remove(item);
            _conversation.StartSendFile(path, _epoch);
            Message = "";
        }
        catch (Exception ex)
        {
            Show(ex.Message, isError: true);
        }
    }

    private bool CanAct() => !IsClosed;

    private bool CanRestartKey() => !IsClosed && (IsKeyReady || IsKeyProblem);

    [RelayCommand(CanExecute = nameof(CanRestartKey))]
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
        catch (Exception) {}
    }
}
