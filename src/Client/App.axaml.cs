using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using Microsoft.Extensions.DependencyInjection;
using src.Client.Data;
using src.Client.Infrastructure;
using src.Client.ViewModels;
using src.Client.Views;

namespace src.Client;

public sealed class App : Application
{
    private ServiceProvider? _services;

    public override void Initialize() => AvaloniaXamlLoader.Load(this);

    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            var collection = new ServiceCollection();
            collection.AddClientServices();
            _services = collection.BuildServiceProvider();

            _services.GetRequiredService<ClientDatabase>().EnsureCreated();

            var shell = _services.GetRequiredService<ShellViewModel>();
            desktop.MainWindow = new MainWindow { DataContext = shell };
            desktop.Exit += (_, _) => _services.Dispose();

            _ = shell.InitializeAsync();
        }

        base.OnFrameworkInitializationCompleted();
    }
}
