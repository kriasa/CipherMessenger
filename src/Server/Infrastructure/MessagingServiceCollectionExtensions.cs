using src.Server.Events;
using src.Server.Messaging;

namespace src.Server.Infrastructure;

public static class MessagingServiceCollectionExtensions
{
    public static IServiceCollection AddMessaging(this IServiceCollection services)
    {
        services.AddSingleton<ReceiveRegistry>();
        services.AddSingleton<IEventHub, EventHub>();
        services.AddSingleton<IFragmentBroker, RabbitMqFragmentBroker>();
        return services;
    }
}
