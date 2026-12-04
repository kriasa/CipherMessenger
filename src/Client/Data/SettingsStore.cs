using Microsoft.EntityFrameworkCore;

namespace src.Client.Data;

public sealed class SettingsStore(AccountStorage storage)
{
    public async Task<string?> GetAsync(string key, CancellationToken ct = default)
    {
        await using var db = storage.CreateDbContext();
        return await db.Settings.AsNoTracking()
            .Where(s => s.Key == key)
            .Select(s => s.Value)
            .FirstOrDefaultAsync(ct);
    }

    public async Task SetAsync(string key, string value, CancellationToken ct = default)
    {
        await using var db = storage.CreateDbContext();

        var updated = await db.Settings
            .Where(s => s.Key == key)
            .ExecuteUpdateAsync(u => u.SetProperty(s => s.Value, value), ct);

        if (updated == 0)
        {
            db.Settings.Add(new AppSetting { Key = key, Value = value });
            await db.SaveChangesAsync(ct);
        }
    }

    public async Task RemoveAsync(string key, CancellationToken ct = default)
    {
        await using var db = storage.CreateDbContext();
        await db.Settings.Where(s => s.Key == key).ExecuteDeleteAsync(ct);
    }
}
