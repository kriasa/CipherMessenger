using Microsoft.Extensions.DependencyInjection;
using src.Client.Data;
using src.Client.Navigation;
using src.Client.Network;
using src.Client.Services;
using src.Client.ViewModels;

namespace src.Client.Infrastructure;

public static class ServiceCollectionExtensions
{
    public static IServiceCollection AddClientServices(this IServiceCollection services)
    {
        services.AddSingleton<AppIndexStore>();
        services.AddSingleton<AccountStorage>();
        services.AddSingleton<SettingsStore>();
        services.AddSingleton<ChatHistory>();
        services.AddSingleton<RoomKeyStore>();

        services.AddSingleton<SessionState>();
        services.AddSingleton<ServerConnection>();
        services.AddSingleton<SessionStore>();
        services.AddSingleton<AccountService>();
        services.AddSingleton<EventStreamService>();
        services.AddSingleton<ContactBook>();
        services.AddSingleton<RoomBook>();
        services.AddSingleton<KeyExchangeService>();
        services.AddSingleton<FragmentTransport>();
        services.AddSingleton<ConversationFactory>();
        services.AddSingleton<FileDialogService>();

        services.AddSingleton<NavigationService>();
        services.AddSingleton<ShellViewModel>();
        services.AddTransient<ConnectionViewModel>();
        services.AddTransient<LoginViewModel>();
        services.AddTransient<RegisterViewModel>();
        services.AddTransient<MainViewModel>();
        services.AddTransient<ContactsViewModel>();

        return services;
    }
}
