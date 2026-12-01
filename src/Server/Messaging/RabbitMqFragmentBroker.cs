using System.Threading.Channels;
using Microsoft.Extensions.Options;
using RabbitMQ.Client;
using RabbitMQ.Client.Events;
using src.Server.Application;
using src.Server.Configuration;

namespace src.Server.Messaging;

/// <summary>
/// Реализация на RabbitMQ. Соединение создаётся при первом обращении, поэтому сервер стартует и без брокера
/// (методы обмена в этом случае отвечают Unavailable). Очередь на пару «комната + получатель»: room.{roomId}.{userId}.
/// </summary>
public sealed class RabbitMqFragmentBroker(IOptions<RabbitMqOptions> options, ILogger<RabbitMqFragmentBroker> logger)
    : IFragmentBroker, IAsyncDisposable
{
    private readonly RabbitMqOptions _options = options.Value;
    private readonly SemaphoreSlim _connectLock = new(1, 1);
    private readonly SemaphoreSlim _publishLock = new(1, 1);

    private IConnection? _connection;
    private IChannel? _publishChannel;

    public async Task PublishAsync(Guid roomId, Guid recipientId, byte[] body, CancellationToken ct)
    {
        var queue = QueueName(roomId, recipientId);

        // Канал публикации один, поэтому публикации идут по очереди (порядок фрагментов сохраняется).
        await _publishLock.WaitAsync(ct);
        try
        {
            var channel = await GetPublishChannelAsync(ct);

            // Объявление идемпотентно: очередь создаётся, если получатель ещё не подключался или брокер её удалил.
            await DeclareQueueAsync(channel, queue, ct);

            await channel.BasicPublishAsync(
                exchange: string.Empty,
                routingKey: queue,
                mandatory: false,
                basicProperties: new BasicProperties { DeliveryMode = DeliveryModes.Persistent },
                body: body,
                cancellationToken: ct);
        }
        catch (Exception ex) when (ex is not OperationCanceledException and not AppException)
        {
            throw Unavailable(ex, "опубликовать фрагмент");
        }
        finally
        {
            _publishLock.Release();
        }
    }

    public async Task ConsumeAsync(Guid roomId, Guid userId, Func<byte[], CancellationToken, Task> handler, CancellationToken ct)
    {
        var queue = QueueName(roomId, userId);
        var inbox = Channel.CreateUnbounded<(ulong Tag, byte[] Body)>();

        IChannel channel;
        try
        {
            var connection = await GetConnectionAsync(ct);
            channel = await connection.CreateChannelAsync(cancellationToken: ct);
        }
        catch (Exception ex) when (ex is not OperationCanceledException and not AppException)
        {
            throw Unavailable(ex, "подключиться к очереди");
        }

        try
        {
            try
            {
                // Prefetch ограничивает число неподтверждённых фрагментов, поэтому inbox не растёт бесконтрольно.
                await channel.BasicQosAsync(0, _options.Prefetch, false, ct);
                await DeclareQueueAsync(channel, queue, ct);

                var consumer = new AsyncEventingBasicConsumer(channel);
                consumer.ReceivedAsync += (_, args) =>
                {
                    inbox.Writer.TryWrite((args.DeliveryTag, args.Body.ToArray()));
                    return Task.CompletedTask;
                };
                await channel.BasicConsumeAsync(queue, autoAck: false, consumer, ct);
            }
            catch (Exception ex) when (ex is not OperationCanceledException and not AppException)
            {
                throw Unavailable(ex, "начать приём из очереди");
            }

            try
            {
                await foreach (var (tag, body) in inbox.Reader.ReadAllAsync(ct))
                {
                    await handler(body, ct);

                    // Подтверждение только после успешной передачи клиенту: брокер удаляет фрагмент.
                    try
                    {
                        await channel.BasicAckAsync(tag, multiple: false, ct);
                    }
                    catch (Exception ex) when (ex is not OperationCanceledException)
                    {
                        throw Unavailable(ex, "подтвердить фрагмент");
                    }
                }
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                // штатное завершение: клиент отключился, вышел из комнаты или комната закрыта
            }
        }
        finally
        {
            // Закрытие канала возвращает неподтверждённые фрагменты в очередь.
            await DisposeQuietlyAsync(channel);
        }
    }

    public async Task DeleteRoomQueuesAsync(Guid roomId, IEnumerable<Guid> userIds, CancellationToken ct)
    {
        try
        {
            var connection = await GetConnectionAsync(ct);

            // Отдельный короткоживущий канал: ошибка удаления не должна ломать канал публикации.
            await using var channel = await connection.CreateChannelAsync(cancellationToken: ct);
            foreach (var userId in userIds)
                await channel.QueueDeleteAsync(QueueName(roomId, userId), ifUnused: false, ifEmpty: false, cancellationToken: ct);
        }
        catch (Exception ex) when (ex is not OperationCanceledException and not AppException)
        {
            throw Unavailable(ex, "удалить очереди комнаты");
        }
    }

    public async Task<bool> IsAvailableAsync(CancellationToken ct)
    {
        try
        {
            var connection = await GetConnectionAsync(ct);
            return connection.IsOpen;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogDebug(ex, "RabbitMQ недоступен");
            return false;
        }
    }

    public async ValueTask DisposeAsync()
    {
        if (_publishChannel is not null) await DisposeQuietlyAsync(_publishChannel);
        if (_connection is not null)
        {
            try { await _connection.DisposeAsync(); }
            catch (Exception ex) { logger.LogWarning(ex, "Ошибка при закрытии соединения с RabbitMQ"); }
        }
    }

    private static string QueueName(Guid roomId, Guid userId) => $"room.{roomId:N}.{userId:N}";

    private Task DeclareQueueAsync(IChannel channel, string queue, CancellationToken ct)
        => channel.QueueDeclareAsync(
            queue,
            durable: true,
            exclusive: false,
            autoDelete: false,
            // Очередь, к которой никто не обращался указанное время, удаляется брокером сама.
            arguments: new Dictionary<string, object?> { ["x-expires"] = _options.QueueExpiresMinutes * 60_000 },
            cancellationToken: ct);

    private async Task<IConnection> GetConnectionAsync(CancellationToken ct)
    {
        if (_connection is not null) return _connection;

        await _connectLock.WaitAsync(ct);
        try
        {
            // Дальше соединение само восстанавливается после обрыва (AutomaticRecoveryEnabled), заново его не создаём.
            if (_connection is not null) return _connection;

            var factory = new ConnectionFactory
            {
                HostName = _options.HostName,
                Port = _options.Port,
                UserName = _options.UserName,
                Password = _options.Password,
                VirtualHost = _options.VirtualHost,
                AutomaticRecoveryEnabled = true
            };

            _connection = await factory.CreateConnectionAsync("chat-server", ct);
            logger.LogInformation("Подключено к RabbitMQ {Host}:{Port}", _options.HostName, _options.Port);
            return _connection;
        }
        finally
        {
            _connectLock.Release();
        }
    }

    /// <summary>Вызывается только под _publishLock.</summary>
    private async Task<IChannel> GetPublishChannelAsync(CancellationToken ct)
    {
        if (_publishChannel is { IsOpen: true } open) return open;

        // Канал закрывается при ошибке уровня канала и сам не восстанавливается: пересоздаём.
        if (_publishChannel is not null)
        {
            await DisposeQuietlyAsync(_publishChannel);
            _publishChannel = null;
        }

        var connection = await GetConnectionAsync(ct);

        // Подтверждения публикации: PublishAsync завершается только когда брокер принял сообщение.
        _publishChannel = await connection.CreateChannelAsync(
            new CreateChannelOptions(publisherConfirmationsEnabled: true, publisherConfirmationTrackingEnabled: true),
            ct);
        return _publishChannel;
    }

    private async Task DisposeQuietlyAsync(IChannel channel)
    {
        try { await channel.DisposeAsync(); }
        catch (Exception ex) { logger.LogDebug(ex, "Ошибка при закрытии канала RabbitMQ"); }
    }

    private AppException Unavailable(Exception ex, string action)
    {
        logger.LogWarning(ex, "RabbitMQ: не удалось {Action}", action);
        return AppException.Unavailable("Брокер сообщений недоступен");
    }
}
