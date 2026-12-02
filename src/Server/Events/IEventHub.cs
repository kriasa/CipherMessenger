using System.Threading.Channels;

namespace src.Server.Events;

/// <summary>Рассылка событий подключённым клиентам. События нигде не сохраняются.</summary>
public interface IEventHub
{
    /// <summary>Отправляет событие всем активным подписчикам пользователя. Не блокирует и не бросает исключений.</summary>
    void Publish(Guid recipientId, AppEvent appEvent);

    /// <summary>Подписывает пользователя на события. Подписку нужно освободить (Dispose) при завершении потока.</summary>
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
