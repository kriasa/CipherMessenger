using Microsoft.EntityFrameworkCore;

namespace src.Client.Data;

public sealed class ChatHistory(AccountStorage storage)
{
    public async Task<IReadOnlyList<StoredMessage>> LoadAsync(
        Guid roomId, int limit = 100, DateTime? beforeUtc = null, CancellationToken ct = default)
    {
        await using var db = storage.CreateDbContext();

        var query = db.Messages.AsNoTracking().Where(m => m.RoomId == roomId);
        if (beforeUtc is { } before) query = query.Where(m => m.SentAtUtc < before);

        var rows = await query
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

    public async Task DeleteAsync(Guid messageId, CancellationToken ct = default)
    {
        await using var db = storage.CreateDbContext();
        await db.Messages.Where(m => m.Id == messageId).ExecuteDeleteAsync(ct);
    }

    public async Task PruneAsync(IReadOnlyCollection<Guid> openRoomIds, CancellationToken ct = default)
    {
        await using var db = storage.CreateDbContext();
        var keep = openRoomIds.ToList();
        await db.Messages.Where(m => !keep.Contains(m.RoomId)).ExecuteDeleteAsync(ct);
    }
}
