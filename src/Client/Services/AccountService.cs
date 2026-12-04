using Grpc.Core;
using src.Client.Data;
using src.Client.Network;
using src.Contracts;

namespace src.Client.Services;

public enum RestoreResult
{
    NoSession,
    Restored,
    ServerUnavailable,
    InUse
}

public sealed record RecentAccount(Guid UserId, string Login, bool HasSession, bool InUse);

public sealed class AccountService(
    ServerConnection connection, SessionState session, SessionStore store, AccountStorage storage, AppIndexStore index)
{
    private static DateTime Deadline => DateTime.UtcNow.AddSeconds(10);

    public async Task RegisterAsync(string login, string password, CancellationToken ct = default)
    {
        await connection.Client<AuthService.AuthServiceClient>().RegisterAsync(
            new RegisterRequest { Login = login, Password = password }, deadline: Deadline, cancellationToken: ct);

        await LoginAsync(login, password, ct);
    }

    public async Task LoginAsync(string login, string password, CancellationToken ct = default)
    {
        var known = index.AccountsFor(connection.Address)
            .FirstOrDefault(a => string.Equals(a.Login, login, StringComparison.OrdinalIgnoreCase));
        if (known is not null && storage.IsOpenInAnotherWindow(known.UserId))
            throw new AccountInUseException();

        var reply = await connection.Client<AuthService.AuthServiceClient>().LoginAsync(
            new LoginRequest { Login = login, Password = password }, deadline: Deadline, cancellationToken: ct);

        var userId = Guid.Parse(reply.UserId);
        var expires = reply.ExpiresAtUtc.ToDateTime();

        if (!storage.TryOpen(userId))
        {
            await TryLogoutOnServerAsync(reply.Token);
            throw new AccountInUseException();
        }

        try
        {
            session.Set(reply.Token, userId, reply.Login);
            await store.SaveAsync(new StoredSession(reply.Token, userId, reply.Login, expires));
            index.RecordLogin(userId, reply.Login, connection.Address);
        }
        catch
        {
            session.Clear();
            storage.Close();
            throw;
        }
    }

    public async Task LogoutAsync()
    {
        var userId = session.UserId;

        await TryLogoutOnServerAsync(session.Token);

        session.Clear();
        await ForgetSessionAsync(userId);
    }

    public async Task ExpireLocalAsync()
    {
        var userId = session.UserId;

        session.Clear();
        await ForgetSessionAsync(userId);
    }

    public async Task<RestoreResult> TryRestoreAsync()
    {
        var last = index.AccountsFor(connection.Address).FirstOrDefault();
        if (last is null || !last.HasSession) return RestoreResult.NoSession;

        var result = await ResumeAsync(last.UserId);
        return result is RestoreResult.Restored or RestoreResult.ServerUnavailable
            ? result
            : RestoreResult.NoSession;
    }

    public async Task<RestoreResult> ResumeAsync(Guid userId)
    {
        if (!storage.TryOpen(userId)) return RestoreResult.InUse;

        var keepOpen = false;
        try
        {
            var saved = await store.LoadAsync();
            if (saved is null || saved.UserId != userId || saved.ExpiresAtUtc <= DateTime.UtcNow)
            {
                await store.ClearAsync();
                index.MarkSessionEnded(userId);
                return RestoreResult.NoSession;
            }

            session.Set(saved.Token, saved.UserId, saved.Login);
            try
            {
                await connection.Client<ContactService.ContactServiceClient>().ListContactsAsync(
                    new ListContactsRequest(), deadline: DateTime.UtcNow.AddSeconds(5));

                index.Touch(userId);
                keepOpen = true;
                return RestoreResult.Restored;
            }
            catch (RpcException ex) when (ex.StatusCode == StatusCode.Unauthenticated)
            {
                session.Clear();
                await store.ClearAsync();
                index.MarkSessionEnded(userId);
                return RestoreResult.NoSession;
            }
            catch (RpcException)
            {
                session.Clear();
                return RestoreResult.ServerUnavailable;
            }
        }
        finally
        {
            if (!keepOpen) storage.Close();
        }
    }

    public IReadOnlyList<RecentAccount> GetRecentAccounts()
        => index.AccountsFor(connection.Address)
            .Select(a => new RecentAccount(a.UserId, a.Login, a.HasSession, storage.IsOpenInAnotherWindow(a.UserId)))
            .ToList();

    private async Task ForgetSessionAsync(Guid? userId)
    {
        try
        {
            if (storage.IsOpen) await store.ClearAsync();
            if (userId is { } id) index.MarkSessionEnded(id);
        }
        finally
        {
            storage.Close();
        }
    }

    private async Task TryLogoutOnServerAsync(string? token)
    {
        if (token is null) return;

        try
        {
            var headers = new Metadata { { "authorization", $"Bearer {token}" } };
            await connection.Client<AuthService.AuthServiceClient>().LogoutAsync(
                new LogoutRequest(), headers: headers, deadline: DateTime.UtcNow.AddSeconds(3));
        }
        catch (RpcException)
        {
        }
    }
}
