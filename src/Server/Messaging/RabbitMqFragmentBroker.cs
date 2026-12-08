using System.Threading.Channels;
using Microsoft.Extensions.Options;
using RabbitMQ.Client;
using RabbitMQ.Client.Events;
using src.Server.Application;
using src.Server.Configuration;

namespace src.Server.Messaging;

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

        await _publishLock.WaitAsync(ct);
        try
        {
            var channel = await GetPublishChannelAsync(ct);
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
            }
        }
        finally
        {
            await DisposeQuietlyAsync(channel);
        }
    }

    public async Task DeleteRoomQueuesAsync(Guid roomId, IEnumerable<Guid> userIds, CancellationToken ct)
    {
        try
        {
            var connection = await GetConnectionAsync(ct);
            await using var channel = await connection.CreateChannelAsync(cancellationToken: ct);
            foreach (var userId in userIds)
            {
                await channel.QueueDeleteAsync(QueueName(roomId, userId), ifUnused: false, ifEmpty: false, cancellationToken: ct);
            }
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

    private bool IsQuorum => _options.QueueType == "quorum";

    private string QueueName(Guid roomId, Guid userId) => IsQuorum ? $"room.q.{roomId:N}.{userId:N}" : $"room.{roomId:N}.{userId:N}";

    private Task DeclareQueueAsync(IChannel channel, string queue, CancellationToken ct)
    {
        var arguments = new Dictionary<string, object?>
        {
            ["x-expires"] = _options.QueueExpiresMinutes * 60_000
        };

        if (IsQuorum) arguments["x-queue-type"] = "quorum";

        return channel.QueueDeclareAsync(
            queue,
            durable: true,
            exclusive: false,
            autoDelete: false,
            arguments: arguments,
            cancellationToken: ct);
    }

    private IReadOnlyList<AmqpTcpEndpoint> Endpoints()
    {
        if (_options.Hosts.Count == 0) return [new AmqpTcpEndpoint(_options.HostName, _options.Port)];

        return _options.Hosts.Select(entry =>
        {
            var colon = entry.LastIndexOf(':');
            return colon > 0 && int.TryParse(entry[(colon + 1)..], out var port)
                ? new AmqpTcpEndpoint(entry[..colon], port)
                : new AmqpTcpEndpoint(entry, _options.Port);
        }).ToList();
    }

    private async Task<IConnection> GetConnectionAsync(CancellationToken ct)
    {
        if (_connection is not null) return _connection;

        await _connectLock.WaitAsync(ct);
        try
        {
            if (_connection is not null) return _connection;

            var factory = new ConnectionFactory
            {
                UserName = _options.UserName,
                Password = _options.Password,
                VirtualHost = _options.VirtualHost,
                AutomaticRecoveryEnabled = true
            };

            _connection = await factory.CreateConnectionAsync(Endpoints(), "chat-server", ct);
            logger.LogInformation("Подключено к RabbitMQ {Endpoint}, очереди: {QueueType}",_connection.Endpoint, _options.QueueType);
            return _connection;
        }
        finally
        {
            _connectLock.Release();
        }
    }
    private async Task<IChannel> GetPublishChannelAsync(CancellationToken ct)
    {
        if (_publishChannel is { IsOpen: true } open) return open;
        if (_publishChannel is not null)
        {
            await DisposeQuietlyAsync(_publishChannel);
            _publishChannel = null;
        }

        var connection = await GetConnectionAsync(ct);
        _publishChannel = await connection.CreateChannelAsync(new CreateChannelOptions(publisherConfirmationsEnabled: true, publisherConfirmationTrackingEnabled: true),ct);
        return _publishChannel;
    }

    private async Task DisposeQuietlyAsync(IChannel channel)
    {
        try { 
            await channel.DisposeAsync(); 
        }
        catch (Exception ex) { 
            logger.LogDebug(ex, "Ошибка при закрытии канала RabbitMQ"); 
        }
    }

    private AppException Unavailable(Exception ex, string action)
    {
        logger.LogWarning(ex, "RabbitMQ: не удалось {Action}", action);
        return AppException.Unavailable("Брокер сообщений недоступен");
    }
}
