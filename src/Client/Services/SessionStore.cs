using src.Client.Data;

namespace src.Client.Services;

public sealed record StoredSession(string Token, Guid UserId, string Login, DateTime ExpiresAtUtc);

/// <summary>
/// Сохраняет сессию в локальной базе, чтобы не вводить пароль при каждом запуске.
/// Хранится только токен сессии (пароль — никогда); токен лежит открытым текстом в файле базы пользователя.
/// </summary>
public sealed class SessionStore(SettingsStore settings)
{
    private const string TokenKey = "session_token";
    private const string UserIdKey = "session_user_id";
    private const string LoginKey = "session_login";
    private const string ExpiresKey = "session_expires_utc";

    public async Task SaveAsync(StoredSession session)
    {
        await settings.SetAsync(TokenKey, session.Token);
        await settings.SetAsync(UserIdKey, session.UserId.ToString());
        await settings.SetAsync(LoginKey, session.Login);
        await settings.SetAsync(ExpiresKey, session.ExpiresAtUtc.ToString("O"));
    }

    public async Task<StoredSession?> LoadAsync()
    {
        var token = await settings.GetAsync(TokenKey);
        var userId = await settings.GetAsync(UserIdKey);
        var login = await settings.GetAsync(LoginKey);
        var expires = await settings.GetAsync(ExpiresKey);

        if (token is null || login is null
            || !Guid.TryParse(userId, out var id)
            || !DateTime.TryParse(expires, null, System.Globalization.DateTimeStyles.RoundtripKind, out var exp))
            return null;

        return new StoredSession(token, id, login, exp.ToUniversalTime());
    }

    public async Task ClearAsync()
    {
        await settings.RemoveAsync(TokenKey);
        await settings.RemoveAsync(UserIdKey);
        await settings.RemoveAsync(LoginKey);
        await settings.RemoveAsync(ExpiresKey);
    }
}
