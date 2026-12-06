namespace src.Server.Messaging;

public interface IFragmentBroker
{
    Task PublishAsync(Guid roomId, Guid recipientId, byte[] body, CancellationToken ct);
    Task ConsumeAsync(Guid roomId, Guid userId, Func<byte[], CancellationToken, Task> handler, CancellationToken ct);
    Task DeleteRoomQueuesAsync(Guid roomId, IEnumerable<Guid> userIds, CancellationToken ct);
    Task<bool> IsAvailableAsync(CancellationToken ct);
}
