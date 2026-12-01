using src.Server.Application;

namespace src.Server.Infrastructure;

public static class ApplicationServiceCollectionExtensions
{
    public static IServiceCollection AddApplicationServices(this IServiceCollection services)
    {
        services.AddScoped<AccountManager>();
        services.AddScoped<RoomManager>();
        services.AddScoped<ContactManager>();
        services.AddScoped<MessageManager>();
        return services;
    }
}
