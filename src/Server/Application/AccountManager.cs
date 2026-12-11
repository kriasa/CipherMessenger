using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Npgsql;
using src.Server.Configuration;
using src.Server.Data;
using src.Server.Data.Entities;
using src.Server.Security;

namespace src.Server.Application;

public sealed record RegisteredUser(Guid UserId, string Login);

public sealed record LoginResult(string Token, DateTime ExpiresAtUtc, Guid UserId, string Login);

public sealed class AccountManager(
    ChatDbContext db,
    PasswordHasher hasher,
    TimeProvider time,
    IOptions<LimitsOptions> limits,
    ILogger<AccountManager> logger)
{
    private const int MinLoginLength = 3;
    private const int MaxLoginLength = 32;
    private const int MinPasswordLength = 8;
    private const int MaxPasswordLength = 128;
    private static readonly Regex LoginFormat = new("^[A-Za-z0-9_.-]+$", RegexOptions.Compiled);

    public async Task<RegisteredUser> RegisterAsync(string login, string password, CancellationToken ct)
    {
        ValidateLogin(login);
        ValidatePassword(password);

        var normalized = login.ToLowerInvariant();
        if (await db.Users.AnyAsync(u => u.LoginNormalized == normalized, ct))
            throw LoginTaken();

        var (hash, salt, iterations) = hasher.Hash(password);
        var user = new User
        {
            Login = login,
            LoginNormalized = normalized,
            PasswordHash = hash,
            PasswordSalt = salt,
            PasswordIterations = iterations
        };
        db.Users.Add(user);

        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateException ex) when (ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation })
        {
            throw LoginTaken();
        }

        logger.LogInformation("Зарегистрирован пользователь {Login}", login);
        return new RegisteredUser(user.Id, user.Login);
    }

    public async Task<LoginResult> LoginAsync(string login, string password, CancellationToken ct)
    {
        if (login.Length is 0 or > MaxLoginLength || password.Length is 0 or > MaxPasswordLength)
            throw InvalidCredentials();

        var normalized = login.ToLowerInvariant();
        var user = await db.Users.FirstOrDefaultAsync(u => u.LoginNormalized == normalized, ct);

        if (user is null)
        {
            hasher.BurnTime(password);
            throw InvalidCredentials();
        }
        if (!hasher.Verify(password, user.PasswordSalt, user.PasswordIterations, user.PasswordHash))
            throw InvalidCredentials();

        var now = time.GetUtcNow().UtcDateTime;
        var expires = now.AddHours(limits.Value.SessionHours);
        var token = SessionTokens.Generate();

        await db.Sessions.Where(s => s.UserId == user.Id && s.ExpiresAtUtc < now).ExecuteDeleteAsync(ct);

        db.Sessions.Add(new Session
        {
            UserId = user.Id,
            TokenHash = SessionTokens.Hash(token),
            CreatedAtUtc = now,
            ExpiresAtUtc = expires
        });
        await db.SaveChangesAsync(ct);

        return new LoginResult(token, expires, user.Id, user.Login);
    }

    public async Task LogoutAsync(Guid sessionId, CancellationToken ct)
    {
        var now = time.GetUtcNow().UtcDateTime;
        await db.Sessions
            .Where(s => s.Id == sessionId)
            .ExecuteUpdateAsync(s => s.SetProperty(x => x.RevokedAtUtc, (DateTime?)now), ct);
    }

    private static void ValidateLogin(string login)
    {
        if (login.Length is < MinLoginLength or > MaxLoginLength || !LoginFormat.IsMatch(login))
            throw AppException.InvalidArgument(
                $"Логин: {MinLoginLength}–{MaxLoginLength} символов, допустимы A-Z a-z 0-9 _ . -");
    }

    private static void ValidatePassword(string password)
    {
        if (password.Length is < MinPasswordLength or > MaxPasswordLength)
            throw AppException.InvalidArgument($"Пароль: {MinPasswordLength}–{MaxPasswordLength} символов");
    }

    private static AppException LoginTaken() => AppException.AlreadyExists("Логин уже занят");

    private static AppException InvalidCredentials() => AppException.Unauthenticated("Неверный логин или пароль");
}
