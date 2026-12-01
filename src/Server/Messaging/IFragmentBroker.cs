namespace src.Server.Messaging;

/// <summary>
/// Очередь сообщений с точки зрения сервера. Для каждой пары «комната + получатель» существует отдельная очередь.
/// В брокере лежат только сериализованные фрагменты шифротекста до момента доставки.
/// </summary>
public interface IFragmentBroker
{
    /// <summary>Кладёт фрагмент в очередь получателя. Завершается, когда брокер подтвердил приём.</summary>
    Task PublishAsync(Guid roomId, Guid recipientId, byte[] body, CancellationToken ct);

    /// <summary>
    /// Читает очередь получателя и вызывает handler для каждого фрагмента по порядку.
    /// Подтверждение брокеру отправляется только после успешного завершения handler: тогда фрагмент удаляется
    /// из брокера. Если handler бросил исключение или соединение оборвалось, неподтверждённые фрагменты возвращаются в очередь.
    /// Метод завершается нормально при отмене <paramref name="ct"/>.
    /// </summary>
    Task ConsumeAsync(Guid roomId, Guid userId, Func<byte[], CancellationToken, Task> handler, CancellationToken ct);

    /// <summary>Удаляет очереди комнаты вместе с недоставленными фрагментами.</summary>
    Task DeleteRoomQueuesAsync(Guid roomId, IEnumerable<Guid> userIds, CancellationToken ct);

    Task<bool> IsAvailableAsync(CancellationToken ct);
}
