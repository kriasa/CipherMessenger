using src.Server.Messaging;

namespace src.Server.Infrastructure;

public static class MessagingServiceCollectionExtensions
{
    /// <summary>Брокер сообщений и реестр потоков приёма (один экземпляр на весь сервер).</summary>
    public static IServiceCollection AddMessaging(this IServiceCollection services)
    {
        services.AddSingleton<ReceiveRegistry>();
        services.AddSingleton<IFragmentBroker, RabbitMqFragmentBroker>();
        return services;
    }
}
