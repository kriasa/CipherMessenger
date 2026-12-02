using System.Collections.Concurrent;
using System.Threading.Channels;

namespace src.Server.Events;

/// <summary>
/// Хаб событий в памяти сервера (один экземпляр на процесс). У каждого подписчика своя ограниченная очередь:
/// медленный клиент не тормозит остальных, при переполнении отбрасываются самые старые события.
/// </summary>
public sealed class EventHub : IEventHub
{
    private const int QueueCapacity = 256;

    private readonly ConcurrentDictionary<Guid, ConcurrentDictionary<Guid, Channel<AppEvent>>> _subscribers = new();

    public void Publish(Guid recipientId, AppEvent appEvent)
    {
        if (!_subscribers.TryGetValue(recipientId, out var subscriptions)) return;

        foreach (var channel in subscriptions.Values)
            channel.Writer.TryWrite(appEvent);
    }

    public EventSubscription Subscribe(Guid userId)
    {
        var channel = Channel.CreateBounded<AppEvent>(new BoundedChannelOptions(QueueCapacity)
        {
            FullMode = BoundedChannelFullMode.DropOldest,
            SingleReader = true,
            SingleWriter = false
        });

        var subscriptionId = Guid.NewGuid();

        // Словарь пользователя не удаляем даже когда он опустел: так подписка не может потеряться из-за гонки.
        var subscriptions = _subscribers.GetOrAdd(userId, _ => new ConcurrentDictionary<Guid, Channel<AppEvent>>());
        subscriptions[subscriptionId] = channel;

        return new EventSubscription(channel.Reader, () =>
        {
            subscriptions.TryRemove(subscriptionId, out _);
            channel.Writer.TryComplete();
        });
    }
}
