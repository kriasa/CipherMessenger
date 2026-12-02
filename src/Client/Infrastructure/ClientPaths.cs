namespace src.Client.Infrastructure;

public static class ClientPaths
{
    public static string DataDirectory { get; } = EnsureDirectory();
    public static string DatabaseFile => Path.Combine(DataDirectory, "client.db");
    private static string EnsureDirectory()
    {
        var path = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "ChatClient");
        Directory.CreateDirectory(path);
        return path;
    }
}
