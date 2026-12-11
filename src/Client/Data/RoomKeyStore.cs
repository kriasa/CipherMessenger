using Microsoft.EntityFrameworkCore;

namespace src.Client.Data;

public sealed class RoomKeyStore(AccountStorage storage)
{
    public async Task<IReadOnlyList<StoredRoomKey>> LoadAsync(Guid roomId, CancellationToken ct = default)
    {
        await using var db = storage.CreateDbContext();
        return await db.RoomKeys.AsNoTracking().Where(k => k.RoomId == roomId).ToListAsync(ct);
    }

    public async Task SaveAsync(Guid roomId, uint epoch, byte[] key, CancellationToken ct = default)
    {
        await using var db = storage.CreateDbContext();

        if (await db.RoomKeys.AnyAsync(k => k.RoomId == roomId && k.Epoch == epoch, ct)) return;

        db.RoomKeys.Add(new StoredRoomKey { RoomId = roomId, Epoch = epoch, Key = key });
        await db.SaveChangesAsync(ct);

        if (epoch > 1)
        {
            var oldest = epoch - 1;
            await db.RoomKeys.Where(k => k.RoomId == roomId && k.Epoch < oldest).ExecuteDeleteAsync(ct);
        }
    }

    public async Task PruneAsync(IReadOnlyCollection<Guid> openRoomIds, CancellationToken ct = default)
    {
        await using var db = storage.CreateDbContext();
        var keep = openRoomIds.ToList();
        await db.RoomKeys.Where(k => !keep.Contains(k.RoomId)).ExecuteDeleteAsync(ct);
    }
}
