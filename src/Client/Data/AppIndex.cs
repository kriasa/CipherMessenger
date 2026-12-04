namespace src.Client.Data;

public sealed class AppIndex
{
    public string? ServerAddress { get; set; }
    public List<KnownAccount> Accounts { get; set; } = [];
}

public sealed class KnownAccount
{
    public Guid UserId { get; set; }
    public string Login { get; set; } = "";
    public string Server { get; set; } = "";
    public DateTime LastUsedUtc { get; set; }
    public bool HasSession { get; set; }
}
