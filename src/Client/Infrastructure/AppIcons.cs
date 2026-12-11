using Avalonia.Media.Imaging;
using Avalonia.Platform;

namespace src.Client.Infrastructure;

/// <summary>
/// Картинки из папки Assets. Если файла нет, возвращается null и интерфейс показывает запасной вариант
/// (круг с буквой), поэтому отсутствие картинки приложение не ломает.
/// </summary>
public static class AppIcons
{
    private static readonly Lazy<Bitmap?> ChatIcon = new(() => Load("chat.png"));

    private static readonly Lazy<Bitmap?> EmptyImage = new(() => Load("empty.png"));

    /// <summary>Картинка для пустого списка чатов: Assets/empty.png (если файла нет, ничего не показывается).</summary>
    public static Bitmap? Empty => EmptyImage.Value;

    /// <summary>Значок чата: Assets/chat.png.</summary>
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
