using Avalonia.Media.Imaging;
using Avalonia.Platform;

namespace src.Client.Infrastructure;

public static class AppIcons
{
    private static readonly Lazy<Bitmap?> ChatIcon = new(() => Load("chat.png"));

    public static Bitmap? Chat => ChatIcon.Value;

    private static Bitmap? Load(string name)
    {
        try
        {
            using var stream = AssetLoader.Open(new Uri($"avares://Client/Assets/{name}"));
            return new Bitmap(stream);
        }
        catch (Exception)
        {
            return null;
        }
    }
}
