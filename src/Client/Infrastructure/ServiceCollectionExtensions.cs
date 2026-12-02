using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using src.Client.Data;
using src.Client.Navigation;
using src.Client.Network;
using src.Client.ViewModels;

namespace src.Client.Infrastructure;

public static class ServiceCollectionExtensions
{
    public static IServiceCollection AddClientServices(this IServiceCollection services)
    {
        services.AddDbContextFactory<ClientDbContext>(o => o.UseSqlite($"Data Source={ClientPaths.DatabaseFile}"));
        services.AddSingleton<ClientDatabase>();
        services.AddSingleton<SettingsStore>();

        services.AddSingleton<SessionState>();
        services.AddSingleton<ServerConnection>();

        services.AddSingleton<NavigationService>();
        services.AddSingleton<ShellViewModel>();
        services.AddTransient<ConnectionViewModel>();

        return services;
    }
}
