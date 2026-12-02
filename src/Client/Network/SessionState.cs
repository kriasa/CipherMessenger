namespace src.Client.Network;

public sealed class SessionState
{
    public string? Token { get; private set; }
    public Guid? UserId { get; private set; }
    public string? Login { get; private set; }

    public bool IsAuthenticated => Token is not null;

    public event Action? Changed;

    public void Set(string token, Guid userId, string login)
    {
        Token = token;
        UserId = userId;
        Login = login;
        Changed?.Invoke();
    }

    public void Clear()
    {
        Token = null;
        UserId = null;
        Login = null;
        Changed?.Invoke();
    }
}
