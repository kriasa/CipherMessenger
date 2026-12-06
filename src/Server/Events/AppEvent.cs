namespace src.Server.Events;

public enum EventKind
{
    Subscribed,
    ContactRequestReceived,
    ContactRequestAccepted,
    ContactRequestDeclined,
    ContactRequestCancelled,
    ContactRemoved,
    RoomCreated,
    RoomClosed,
    PeerJoined,
    PeerLeft,
    PeerDhPublic,
    KeyExchangeRestarted
}

public sealed record AppEvent(
    EventKind Kind,
    DateTime OccurredAtUtc,
    Guid? UserId = null,
    string? Login = null,
    Guid? RoomId = null,
    int KeyEpoch = 0);
