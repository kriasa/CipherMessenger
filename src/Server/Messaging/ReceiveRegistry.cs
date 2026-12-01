using System.Collections.Concurrent;

namespace src.Server.Messaging;

/// <summary>
/// Учёт активных потоков приёма (Receive). Для пары «комната + пользователь» активен только один поток:
/// новый заменяет старый (например, после обрыва сети), иначе фрагменты разделились бы между потоками.
/// Через реестр же потоки прерываются при закрытии комнаты.
/// </summary>
public sealed class ReceiveRegistry
{
    private readonly ConcurrentDictionary<(Guid Room, Guid User), ReceiveRegistration> _active = new();

    public ReceiveRegistration Register(Guid roomId, Guid userId, CancellationToken callToken)
    {
        var key = (roomId, userId);
        var registration = new ReceiveRegistration(this, key, CancellationTokenSource.CreateLinkedTokenSource(callToken));

        _active.AddOrUpdate(
            key,
            registration,
            (_, existing) =>
            {
                existing.Cancel(superseded: true);
                return registration;
            });

        return registration;
    }

    /// <summary>Прерывает все потоки приёма комнаты (она закрыта).</summary>
    public void CancelRoom(Guid roomId)
    {
        foreach (var (key, registration) in _active)
            if (key.Room == roomId) registration.Cancel(superseded: false);
    }

    internal void Remove((Guid Room, Guid User) key, ReceiveRegistration registration)
        => _active.TryRemove(new KeyValuePair<(Guid Room, Guid User), ReceiveRegistration>(key, registration));
}

public sealed class ReceiveRegistration : IDisposable
{
    private readonly ReceiveRegistry _owner;
    private readonly (Guid Room, Guid User) _key;
    private readonly CancellationTokenSource _cts;
    private volatile bool _superseded;

    internal ReceiveRegistration(ReceiveRegistry owner, (Guid Room, Guid User) key, CancellationTokenSource cts)
    {
        _owner = owner;
        _key = key;
        _cts = cts;
    }

    /// <summary>Отменяется при отключении клиента, замене потока другим и закрытии комнаты.</summary>
    public CancellationToken Token => _cts.Token;

    /// <summary>Поток заменён новым подключением того же пользователя.</summary>
    public bool Superseded => _superseded;

    internal void Cancel(bool superseded)
    {
        if (superseded) _superseded = true;
        try { _cts.Cancel(); }
        catch (ObjectDisposedException) { /* поток уже завершился */ }
    }

    public void Dispose()
    {
        _owner.Remove(_key, this);
        _cts.Dispose();
    }
}
