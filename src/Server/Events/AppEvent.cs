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

/// <summary>Событие для клиента. Не зависит от gRPC: в proto его переводит EventGrpcService.</summary>
public sealed record AppEvent(
    EventKind Kind,
    DateTime OccurredAtUtc,
    Guid? UserId = null,
    string? Login = null,
    Guid? RoomId = null,
    int KeyEpoch = 0);
