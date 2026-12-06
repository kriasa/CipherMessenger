using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using Avalonia.Threading;
using Microsoft.Extensions.DependencyInjection;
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
        InstallGlobalErrorHandlers();

        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            var collection = new ServiceCollection();
            collection.AddClientServices();
            _services = collection.BuildServiceProvider();

            var shell = _services.GetRequiredService<ShellViewModel>();
            desktop.MainWindow = new MainWindow { DataContext = shell };
            desktop.Exit += (_, _) => _services.Dispose();

            _ = shell.InitializeAsync();
        }

        base.OnFrameworkInitializationCompleted();
    }
    private static void InstallGlobalErrorHandlers()
    {
        TaskScheduler.UnobservedTaskException += (_, e) =>
        {
            System.Diagnostics.Trace.TraceError("Необработанная ошибка задачи: " + e.Exception);
            e.SetObserved();
        };

        Dispatcher.UIThread.UnhandledException += (_, e) =>
        {
            System.Diagnostics.Trace.TraceError("Необработанная ошибка интерфейса: " + e.Exception);
            e.Handled = true;
        };

        AppDomain.CurrentDomain.UnhandledException += (_, e) =>
            System.Diagnostics.Trace.TraceError("Критическая ошибка: " + e.ExceptionObject);
    }
}
