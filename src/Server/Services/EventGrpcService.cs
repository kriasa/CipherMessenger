using Google.Protobuf.WellKnownTypes;
using Grpc.Core;
using src.Contracts;
using src.Server.Events;
using src.Server.Security;

namespace src.Server.Services;

/// <summary>Поток событий для клиента. Сами события создают прикладные сервисы и кладут в <see cref="IEventHub"/>.</summary>
public sealed class EventGrpcService(IEventHub hub, TimeProvider time) : EventService.EventServiceBase
{
    public override async Task Subscribe(
        SubscribeRequest request, IServerStreamWriter<ServerEvent> responseStream, ServerCallContext context)
    {
        // Сначала подписываемся и только потом отправляем SUBSCRIBED: событие, наступившее между ними, не потеряется.
        using var subscription = hub.Subscribe(context.GetUserId());

        await responseStream.WriteAsync(ToProto(new AppEvent(EventKind.Subscribed, time.GetUtcNow().UtcDateTime)));

        try
        {
            await foreach (var appEvent in subscription.Reader.ReadAllAsync(context.CancellationToken))
                await responseStream.WriteAsync(ToProto(appEvent));
        }
        catch (OperationCanceledException) when (context.CancellationToken.IsCancellationRequested)
        {
            // клиент закрыл поток или сервер останавливается
        }
    }

    private static ServerEvent ToProto(AppEvent e)
    {
        var message = new ServerEvent
        {
            Type = e.Kind switch
            {
                EventKind.Subscribed => EventType.Subscribed,
                EventKind.ContactRequestReceived => EventType.ContactRequestReceived,
                EventKind.ContactRequestAccepted => EventType.ContactRequestAccepted,
                EventKind.ContactRequestDeclined => EventType.ContactRequestDeclined,
                EventKind.ContactRequestCancelled => EventType.ContactRequestCancelled,
                EventKind.ContactRemoved => EventType.ContactRemoved,
                EventKind.RoomCreated => EventType.RoomCreated,
                EventKind.RoomClosed => EventType.RoomClosed,
                EventKind.PeerJoined => EventType.PeerJoined,
                EventKind.PeerLeft => EventType.PeerLeft,
                EventKind.PeerDhPublic => EventType.PeerDhPublic,
                EventKind.KeyExchangeRestarted => EventType.KeyExchangeRestarted,
                _ => EventType.Unspecified
            },
            OccurredAtUtc = Timestamp.FromDateTime(DateTime.SpecifyKind(e.OccurredAtUtc, DateTimeKind.Utc)),
            KeyEpoch = (uint)e.KeyEpoch
        };

        if (e.UserId is { } userId) message.UserId = userId.ToString();
        if (e.Login is not null) message.Login = e.Login;
        if (e.RoomId is { } roomId) message.RoomId = roomId.ToString();
        return message;
    }
}
