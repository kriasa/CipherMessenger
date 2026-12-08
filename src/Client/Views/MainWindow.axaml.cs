using Avalonia.Controls;
using Avalonia.Platform;

namespace src.Client.Views;

public partial class MainWindow : Window
{
    public MainWindow()
    {
        InitializeComponent();
        TryLoadIcon();
    }

    private void TryLoadIcon()
    {
        try
        {
            using var stream = AssetLoader.Open(new Uri("avares://Client/Assets/app.png"));
            Icon = new WindowIcon(stream);
        }
        catch (Exception)
        {
        }
    }
}
