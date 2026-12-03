using System.Text.RegularExpressions;

namespace src.Client.Services;

/// <summary>Те же правила, что на сервере; проверка на клиенте нужна только для быстрой подсказки.</summary>
public static partial class CredentialRules
{
    public const int MinLoginLength = 3;
    public const int MaxLoginLength = 32;
    public const int MinPasswordLength = 8;
    public const int MaxPasswordLength = 128;

    [GeneratedRegex("^[A-Za-z0-9_.-]+$")]
    private static partial Regex LoginFormat();

    public static string? ValidateLogin(string login)
        => login.Length is < MinLoginLength or > MaxLoginLength || !LoginFormat().IsMatch(login)
            ? $"Логин: {MinLoginLength}–{MaxLoginLength} символов, допустимы A-Z a-z 0-9 _ . -"
            : null;

    public static string? ValidatePassword(string password)
        => password.Length is < MinPasswordLength or > MaxPasswordLength
            ? $"Пароль: {MinPasswordLength}–{MaxPasswordLength} символов"
            : null;
}
