using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using src.Client.Data;
using src.Client.Navigation;
using src.Client.Network;
using src.Client.Services;
using src.Contracts;

namespace src.Client.ViewModels;

public sealed partial class MainViewModel : ViewModelBase, IDisposable
{
    private readonly SessionState _session;
    private readonly AccountService _account;
    private readonly NavigationService _navigation;
    private readonly ContactBook _contacts;
    private readonly EventStreamService _events;
    private readonly RoomBook _rooms;
    private readonly KeyExchangeService _keys;
    private readonly ChatHistory _history;

    private bool _refreshing;
    private bool _refreshAgain;

    public MainViewModel(
        SessionState session, AccountService account, NavigationService navigation,
        ContactBook contacts, EventStreamService events, RoomBook rooms, KeyExchangeService keys, ChatHistory history)
    {
        _session = session;
        _account = account;
        _navigation = navigation;
        _contacts = contacts;
        _events = events;
        _rooms = rooms;
        _keys = keys;
        _history = history;

        _isOnline = events.IsConnected;
        events.EventReceived += OnEvent;
        events.ConnectionChanged += OnConnectionChanged;

        _ = RefreshAsync();
    }

    public string Greeting => $"Здравствуйте, {_session.Login}!";

    public ObservableCollection<ContactRowViewModel> Incoming { get; } = [];
    public ObservableCollection<ContactRowViewModel> Accepted { get; } = [];
    public ObservableCollection<ContactRowViewModel> Outgoing { get; } = [];
    public ObservableCollection<RoomRowViewModel> Rooms { get; } = [];

    [ObservableProperty] private bool _hasIncoming;
    [ObservableProperty] private bool _hasAccepted;
    [ObservableProperty] private bool _hasOutgoing;
    [ObservableProperty] private bool _hasRooms;

    [ObservableProperty] private bool _isOnline;

    [ObservableProperty] private string _newContactLogin = "";

    [ObservableProperty] private string _message = "";
    [ObservableProperty] private bool _isError;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(SendRequestCommand))]
    private bool _isSending;

    private bool CanSend() => !IsSending;

    [RelayCommand(CanExecute = nameof(CanSend))]
    private async Task SendRequestAsync()
    {
        var login = NewContactLogin.Trim();
        if (login.Length == 0)
        {
            Show("Введите логин пользователя.", isError: true);
            return;
        }

        IsSending = true;
        try
        {
            await _contacts.SendRequestAsync(login);
            NewContactLogin = "";
            Show($"Запрос отправлен пользователю {login}.", isError: false);
            await RefreshAsync();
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

    internal async Task RespondAsync(Guid userId, bool accept)
        => await RunAsync(() => _contacts.RespondAsync(userId, accept));

    internal async Task RemoveAsync(Guid userId)
        => await RunAsync(() => _contacts.RemoveAsync(userId));

    private async Task RunAsync(Func<Task> action)
    {
        try
        {
            await action();
            Message = "";
            await RefreshAsync();
        }
        catch (Exception ex)
        {
            Show(GrpcErrorText.Describe(ex), isError: true);
            await RefreshAsync();
        }
    }

    internal void StartCreateRoom(Guid peerId, string peerLogin)
        => _navigation.NavigateWith<CreateRoomViewModel>(peerId, peerLogin);

    internal void OpenRoom(Guid roomId)
        => _navigation.NavigateWith<RoomViewModel>(roomId);

    internal async Task CloseRoomAsync(Guid roomId)
        => await RunAsync(async () =>
        {
            await _rooms.CloseAsync(roomId);
            _keys.Forget(roomId);
        });

    [RelayCommand]
    private async Task LogoutAsync()
    {
        await _account.LogoutAsync();
        _navigation.NavigateTo<LoginViewModel>();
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
                Apply(await _contacts.ListAsync());
                ApplyRooms(await _rooms.ListAsync());
                await PruneHistoryAsync();
            } while (_refreshAgain);
        }
        catch (Exception ex)
        {
            Show(GrpcErrorText.Describe(ex), isError: true);
        }
        finally
        {
            _refreshing = false;
        }
    }

    private void Apply(IReadOnlyList<ContactInfo> list)
    {
        Fill(Incoming, list.Where(c => c.Status == ContactStatus.Incoming));
        Fill(Accepted, list.Where(c => c.Status == ContactStatus.Accepted));
        Fill(Outgoing, list.Where(c => c.Status == ContactStatus.Outgoing));

        HasIncoming = Incoming.Count > 0;
        HasAccepted = Accepted.Count > 0;
        HasOutgoing = Outgoing.Count > 0;
    }

    private async Task PruneHistoryAsync()
    {
        try
        {
            var open = Rooms.Select(r => r.RoomId).ToList();
            await _history.PruneAsync(open);
            await _keys.PruneAsync(open);
        }
        catch (Exception) { }
    }

    private void ApplyRooms(IReadOnlyList<RoomInfo> list)
    {
        Rooms.Clear();
        foreach (var room in list.Where(r => r.State == RoomState.Open))
            Rooms.Add(new RoomRowViewModel(room, this));

        HasRooms = Rooms.Count > 0;
    }

    private void Fill(ObservableCollection<ContactRowViewModel> target, IEnumerable<ContactInfo> source)
    {
        target.Clear();
        foreach (var info in source.OrderBy(c => c.Login, StringComparer.OrdinalIgnoreCase))
            target.Add(new ContactRowViewModel(info, this));
    }

    private void OnEvent(ServerEvent e)
    {
        switch (e.Type)
        {
            case EventType.Subscribed:
                _ = RefreshAsync();
                break;
            case EventType.ContactRequestReceived:
                Notify($"{e.Login} хочет добавить вас в контакты.");
                break;
            case EventType.ContactRequestAccepted:
                Notify($"{e.Login} принял(а) ваш запрос.");
                break;
            case EventType.ContactRequestDeclined:
                Notify($"{e.Login} отклонил(а) ваш запрос.");
                break;
            case EventType.ContactRequestCancelled:
                Notify($"{e.Login} отменил(а) свой запрос.");
                break;
            case EventType.ContactRemoved:
                Notify($"{e.Login} удалил(а) вас из контактов.");
                break;
            case EventType.RoomCreated:
                Notify($"{e.Login} создал(а) с вами секретный чат.");
                break;
            case EventType.RoomClosed:
                if (Guid.TryParse(e.RoomId, out var closedRoom)) _keys.Forget(closedRoom);
                Notify("Секретный чат закрыт.");
                break;
            case EventType.PeerJoined:
            case EventType.PeerLeft:
                _ = RefreshAsync();
                break;
        }
    }

    private void Notify(string text)
    {
        Show(text, isError: false);
        _ = RefreshAsync();
    }

    private void OnConnectionChanged() => IsOnline = _events.IsConnected;

    private void Show(string text, bool isError)
    {
        Message = text;
        IsError = isError;
    }

    public void Dispose()
    {
        _events.EventReceived -= OnEvent;
        _events.ConnectionChanged -= OnConnectionChanged;
    }
}
