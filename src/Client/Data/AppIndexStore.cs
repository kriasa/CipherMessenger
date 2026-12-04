using System.Text.Json;
using src.Client.Infrastructure;

namespace src.Client.Data;

public sealed class AppIndexStore
{
    private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = true };

    public AppIndex Load()
    {
        for (var attempt = 0; ; attempt++)
        {
            try
            {
                return ReadFile();
            }
            catch (IOException) when (attempt < 3)
            {
                Thread.Sleep(30);
            }
            catch (Exception ex) when (ex is IOException or JsonException)
            {
                return new AppIndex();
            }
        }
    }

    public string? GetServerAddress() => Load().ServerAddress;

    public void SetServerAddress(string address) => Update(i => i.ServerAddress = address);

    public IReadOnlyList<KnownAccount> AccountsFor(string server)
        => Load().Accounts
            .Where(a => string.Equals(a.Server, server, StringComparison.OrdinalIgnoreCase))
            .OrderByDescending(a => a.LastUsedUtc)
            .ToList();

    public void RecordLogin(Guid userId, string login, string server)
        => Update(index =>
        {
            index.Accounts.RemoveAll(a => a.UserId != userId
                                          && string.Equals(a.Server, server, StringComparison.OrdinalIgnoreCase)
                                          && string.Equals(a.Login, login, StringComparison.OrdinalIgnoreCase));

            var account = index.Accounts.FirstOrDefault(a => a.UserId == userId);
            if (account is null)
            {
                account = new KnownAccount { UserId = userId };
                index.Accounts.Add(account);
            }

            account.Login = login;
            account.Server = server;
            account.LastUsedUtc = DateTime.UtcNow;
            account.HasSession = true;
        });

    public void Touch(Guid userId)
        => Update(index =>
        {
            var account = index.Accounts.FirstOrDefault(a => a.UserId == userId);
            if (account is not null) account.LastUsedUtc = DateTime.UtcNow;
        });

    public void MarkSessionEnded(Guid userId)
        => Update(index =>
        {
            var account = index.Accounts.FirstOrDefault(a => a.UserId == userId);
            if (account is null) return;

            account.HasSession = false;
            account.LastUsedUtc = DateTime.UtcNow;
        });

    private void Update(Action<AppIndex> change)
    {
        using var gate = AcquireLock();

        var index = ReadFile();
        change(index);

        var temp = ClientPaths.IndexFile + "." + Guid.NewGuid().ToString("N") + ".tmp";
        File.WriteAllText(temp, JsonSerializer.Serialize(index, JsonOptions));
        File.Move(temp, ClientPaths.IndexFile, overwrite: true);
    }

    private static AppIndex ReadFile()
    {
        if (!File.Exists(ClientPaths.IndexFile)) return new AppIndex();

        using var stream = File.OpenRead(ClientPaths.IndexFile);
        return JsonSerializer.Deserialize<AppIndex>(stream) ?? new AppIndex();
    }

    private static FileStream AcquireLock()
    {
        for (var attempt = 0; ; attempt++)
        {
            try
            {
                return new FileStream(ClientPaths.IndexLockFile, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
            }
            catch (IOException) when (attempt < 100)
            {
                Thread.Sleep(30);
            }
        }
    }
}
