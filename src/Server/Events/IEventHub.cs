using System.Threading.Channels;

namespace src.Server.Events;

public interface IEventHub
{
    void Publish(Guid recipientId, AppEvent appEvent);
    EventSubscription Subscribe(Guid userId);
}

public sealed class EventSubscription : IDisposable
{
    private readonly Action _onDispose;

    internal EventSubscription(ChannelReader<AppEvent> reader, Action onDispose)
    {
        Reader = reader;
        _onDispose = onDispose;
    }

    public ChannelReader<AppEvent> Reader { get; }

    public void Dispose() => _onDispose();
}
