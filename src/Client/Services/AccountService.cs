using Grpc.Core;
using src.Client.Network;
using src.Contracts;

namespace src.Client.Services;

public enum RestoreResult
{
    /// <summary>Сохранённой сессии нет или она недействительна — нужен вход.</summary>
    NoSession,
    /// <summary>Сессия восстановлена и подтверждена сервером.</summary>
    Restored,
    /// <summary>Сервер не ответил: сессия сохранена и будет проверена позже.</summary>
    ServerUnavailable
}

/// <summary>Регистрация, вход, выход и восстановление сессии. (Имя не AuthService: оно занято сгенерированным классом из proto.)</summary>
public sealed class AccountService(ServerConnection connection, SessionState session, SessionStore store)
{
    private static DateTime Deadline => DateTime.UtcNow.AddSeconds(10);

    /// <summary>Создаёт аккаунт и сразу входит под ним.</summary>
    public async Task RegisterAsync(string login, string password, CancellationToken ct = default)
    {
        await connection.Client<AuthService.AuthServiceClient>().RegisterAsync(
            new RegisterRequest { Login = login, Password = password }, deadline: Deadline, cancellationToken: ct);

        await LoginAsync(login, password, ct);
    }

    public async Task LoginAsync(string login, string password, CancellationToken ct = default)
    {
        var reply = await connection.Client<AuthService.AuthServiceClient>().LoginAsync(
            new LoginRequest { Login = login, Password = password }, deadline: Deadline, cancellationToken: ct);

        var userId = Guid.Parse(reply.UserId);
        var expires = reply.ExpiresAtUtc.ToDateTime();

        session.Set(reply.Token, userId, reply.Login);
        await store.SaveAsync(new StoredSession(reply.Token, userId, reply.Login, expires));
    }

    /// <summary>Завершает сессию. Если сервер недоступен, локально выходим всё равно.</summary>
    public async Task LogoutAsync()
    {
        try
        {
            await connection.Client<AuthService.AuthServiceClient>().LogoutAsync(
                new LogoutRequest(), deadline: DateTime.UtcNow.AddSeconds(3));
        }
        catch (RpcException)
        {
            // Токен всё равно истечёт на сервере сам.
        }

        session.Clear();
        await store.ClearAsync();
    }

    /// <summary>Пробует продолжить прежнюю сессию при запуске приложения.</summary>
    public async Task<RestoreResult> TryRestoreAsync()
    {
        var saved = await store.LoadAsync();
        if (saved is null) return RestoreResult.NoSession;

        if (saved.ExpiresAtUtc <= DateTime.UtcNow)
        {
            await store.ClearAsync();
            return RestoreResult.NoSession;
        }

        session.Set(saved.Token, saved.UserId, saved.Login);
        try
        {
            // Дешёвый авторизованный вызов: сервер подтверждает, что токен ещё действует.
            await connection.Client<ContactService.ContactServiceClient>().ListContactsAsync(
                new ListContactsRequest(), deadline: DateTime.UtcNow.AddSeconds(5));
            return RestoreResult.Restored;
        }
        catch (RpcException ex) when (ex.StatusCode == StatusCode.Unauthenticated)
        {
            session.Clear();
            await store.ClearAsync();
            return RestoreResult.NoSession;
        }
        catch (RpcException)
        {
            session.Clear();
            return RestoreResult.ServerUnavailable;
        }
    }
}
