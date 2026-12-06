using Microsoft.EntityFrameworkCore;

namespace src.Client.Data;

public sealed class ChatHistory(AccountStorage storage)
{
    public async Task<IReadOnlyList<StoredMessage>> LoadAsync(Guid roomId, int limit = 200, CancellationToken ct = default)
    {
        await using var db = storage.CreateDbContext();

        var rows = await db.Messages.AsNoTracking()
            .Where(m => m.RoomId == roomId)
            .OrderByDescending(m => m.SentAtUtc)
            .Take(limit)
            .ToListAsync(ct);

        rows.Reverse();
        return rows;
    }

    public async Task<bool> ExistsAsync(Guid messageId, CancellationToken ct = default)
    {
        await using var db = storage.CreateDbContext();
        return await db.Messages.AnyAsync(m => m.Id == messageId, ct);
    }

    public async Task<bool> AddAsync(StoredMessage message, CancellationToken ct = default)
    {
        await using var db = storage.CreateDbContext();

        if (await db.Messages.AnyAsync(m => m.Id == message.Id, ct)) return false;

        db.Messages.Add(message);
        await db.SaveChangesAsync(ct);
        return true;
    }

    public async Task PruneAsync(IReadOnlyCollection<Guid> openRoomIds, CancellationToken ct = default)
    {
        await using var db = storage.CreateDbContext();
        var keep = openRoomIds.ToList();
        await db.Messages.Where(m => !keep.Contains(m.RoomId)).ExecuteDeleteAsync(ct);
    }
}
