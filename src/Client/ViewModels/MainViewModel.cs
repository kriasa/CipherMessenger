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
        ContactBook contacts, EventStreamService events, RoomBook rooms, KeyExchangeService keys,
        ChatHistory history)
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

    public string UserLogin => $"Вы вошли как {_session.Login}";

    public ObservableCollection<RoomRowViewModel> Rooms { get; } = [];

    [ObservableProperty] private bool _hasRooms;

    [ObservableProperty] private bool _isOnline;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ContactsButtonText))]
    private int _incomingCount;

    public string ContactsButtonText => IncomingCount > 0 ? $"Контакты ({IncomingCount})" : "Контакты";

    [ObservableProperty] private string _message = "";
    [ObservableProperty] private bool _isError;

    internal void OpenRoom(Guid roomId)
        => _navigation.NavigateWith<RoomViewModel>(roomId);

    internal async Task CloseRoomAsync(Guid roomId)
    {
        try
        {
            await _rooms.CloseAsync(roomId);
            _keys.Forget(roomId);
            Message = "";
            await RefreshAsync();
        }
        catch (Exception ex)
        {
            Show(GrpcErrorText.Describe(ex), isError: true);
            await RefreshAsync();
        }
    }

    [RelayCommand]
    private void GoToContacts() => _navigation.NavigateTo<ContactsViewModel>();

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
                ApplyRooms(await _rooms.ListAsync());
                IncomingCount = (await _contacts.ListAsync()).Count(c => c.Status == ContactStatus.Incoming);
                await PruneStorageAsync();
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

    private async Task PruneStorageAsync()
    {
        try
        {
            var open = Rooms.Select(r => r.RoomId).ToList();
            await _history.PruneAsync(open);
            await _keys.PruneAsync(open);
        }
        catch (Exception) {  }
    }

    private void ApplyRooms(IReadOnlyList<RoomInfo> list)
    {
        Rooms.Clear();
        foreach (var room in list.Where(r => r.State == RoomState.Open))
            Rooms.Add(new RoomRowViewModel(room, this));

        HasRooms = Rooms.Count > 0;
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
