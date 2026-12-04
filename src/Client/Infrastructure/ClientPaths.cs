namespace src.Client.Infrastructure;

public static class ClientPaths
{
    public const string DataDirArgument = "--data-dir";
    public const string DataDirVariable = "CHAT_CLIENT_DATA";

    public static string Root { get; } = ResolveRoot();

    public static string IndexFile => Path.Combine(Root, "app.json");

    public static string IndexLockFile => Path.Combine(Root, "app.lock");

    public static string AccountDirectory(Guid userId) => Path.Combine(Root, "clients", userId.ToString("D"));

    private static string ResolveRoot()
    {
        var path = FromArguments(Environment.GetCommandLineArgs().Skip(1).ToArray())
                   ?? Environment.GetEnvironmentVariable(DataDirVariable)
                   ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "ChatClient");

        path = Path.GetFullPath(path);
        Directory.CreateDirectory(path);
        return path;
    }

    private static string? FromArguments(string[] args)
    {
        for (var i = 0; i < args.Length; i++)
        {
            if (args[i] == DataDirArgument && i + 1 < args.Length) return args[i + 1];
            if (args[i].StartsWith(DataDirArgument + "=", StringComparison.Ordinal))
                return args[i][(DataDirArgument.Length + 1)..];
        }
        return null;
    }
}
