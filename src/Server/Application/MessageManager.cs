using Google.Protobuf;
using Google.Protobuf.WellKnownTypes;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using src.Contracts;
using src.Server.Configuration;
using src.Server.Data;
using src.Server.Data.Entities;
using src.Server.Messaging;

namespace src.Server.Application;

/// <summary>
/// Передача и приём фрагментов шифротекста. Сервер проверяет права и форму фрагмента, но содержимое не читает
/// и нигде, кроме очереди брокера (до доставки), не хранит. FragmentMessage здесь выступает форматом сериализации
/// сообщений в брокере.
/// </summary>
public sealed class MessageManager(
    ChatDbContext db,
    RoomManager rooms,
    IFragmentBroker broker,
    ReceiveRegistry registry,
    IOptions<LimitsOptions> limits,
    TimeProvider time,
    ILogger<MessageManager> logger)
{
    private const int MaxTotalFragments = 100_000;
    private const int MaxIvBytes = 64;
    private const int MaxFileNameLength = 255;

    private sealed record RoomAccess(int KeyEpoch, Guid PeerId);

    public async Task SendAsync(Guid me, string myLogin, FragmentMessage fragment, CancellationToken ct)
    {
        var roomId = ParseGuid(fragment.RoomId, "room_id");
        var messageId = ParseGuid(fragment.MessageId, "message_id");
        ValidateFragment(fragment);

        var access = await GetAccessAsync(roomId, me, ct);

        // Для отмены эпоху не проверяем: ABORT нужно доставить и для сообщения, начатого до смены ключа.
        if (fragment.Kind == FragmentKind.Data && fragment.KeyEpoch != (uint)access.KeyEpoch)
            throw AppException.FailedPrecondition("Эпоха ключа устарела: обновите состояние комнаты (RoomInfo.key_epoch)");

        // Собираем сообщение заново: поля отправителя и время задаёт только сервер.
        var outgoing = new FragmentMessage
        {
            MessageId = messageId.ToString(),
            RoomId = roomId.ToString(),
            SenderUserId = me.ToString(),
            SenderLogin = myLogin,
            Kind = fragment.Kind,
            SentAtUtc = Timestamp.FromDateTime(time.GetUtcNow().UtcDateTime)
        };

        if (fragment.Kind == FragmentKind.Data)
        {
            outgoing.Index = fragment.Index;
            outgoing.Total = fragment.Total;
            outgoing.ContentType = fragment.ContentType;
            outgoing.FileName = fragment.FileName;
            outgoing.Iv = fragment.Iv;
            outgoing.KeyEpoch = fragment.KeyEpoch;
            outgoing.Payload = fragment.Payload;
        }

        await broker.PublishAsync(roomId, access.PeerId, outgoing.ToByteArray(), ct);
    }

    /// <summary>
    /// Читает очередь пользователя и передаёт фрагменты в <paramref name="deliver"/> (запись в gRPC-поток).
    /// Фрагмент подтверждается брокеру после успешного возврата <paramref name="deliver"/>.
    /// Возвращается нормально при закрытии комнаты, замене потока другим и отключении клиента.
    /// </summary>
    public async Task ReceiveAsync(
        Guid me, Guid roomId, Func<FragmentMessage, CancellationToken, Task> deliver, CancellationToken callAborted)
    {
        await GetAccessAsync(roomId, me, callAborted);

        using var registration = registry.Register(roomId, me, callAborted);
        try
        {
            await broker.ConsumeAsync(roomId, me, async (body, token) =>
            {
                FragmentMessage message;
                try
                {
                    message = FragmentMessage.Parser.ParseFrom(body);
                }
                catch (InvalidProtocolBufferException ex)
                {
                    // Повреждённый фрагмент не должен блокировать очередь: подтверждаем и отбрасываем.
                    logger.LogWarning(ex, "Повреждённый фрагмент в очереди комнаты {Room} отброшен", roomId);
                    return;
                }

                await deliver(message, token);
            }, registration.Token);
        }
        finally
        {
            // Обрыв потока = отключение от комнаты. Если поток заменён новым, пользователь остаётся подключённым.
            if (!registration.Superseded) await MarkDisconnectedAsync(me, roomId);
        }
    }

    private async Task MarkDisconnectedAsync(Guid me, Guid roomId)
    {
        try
        {
            await rooms.LeaveAsync(me, roomId, CancellationToken.None);
        }
        catch (Exception ex)
        {
            logger.LogDebug(ex, "Не удалось отметить отключение {User} от комнаты {Room}", me, roomId);
        }
    }

    /// <summary>Комната существует, пользователь в ней участник, комната открыта и он подключён (JoinRoom).</summary>
    private async Task<RoomAccess> GetAccessAsync(Guid roomId, Guid me, CancellationToken ct)
    {
        var info = await db.Rooms.AsNoTracking()
            .Where(r => r.Id == roomId && r.Members.Any(m => m.UserId == me))
            .Select(r => new
            {
                r.Status,
                r.KeyEpoch,
                PeerId = r.Members.Where(m => m.UserId != me).Select(m => m.UserId).First(),
                MeConnected = r.Members.Where(m => m.UserId == me).Select(m => m.IsConnected).First()
            })
            .FirstOrDefaultAsync(ct)
            ?? throw AppException.NotFound("Комната не найдена");

        if (info.Status != RoomStatus.Open) throw AppException.FailedPrecondition("Комната закрыта");
        if (!info.MeConnected) throw AppException.FailedPrecondition("Сначала подключитесь к комнате (JoinRoom)");

        return new RoomAccess(info.KeyEpoch, info.PeerId);
    }

    private void ValidateFragment(FragmentMessage f)
    {
        switch (f.Kind)
        {
            case FragmentKind.Data:
                if (f.Total is 0 or > MaxTotalFragments)
                    throw AppException.InvalidArgument($"total должно быть от 1 до {MaxTotalFragments}");
                if (f.Index >= f.Total)
                    throw AppException.InvalidArgument("index должен быть меньше total");
                if (f.Payload.IsEmpty)
                    throw AppException.InvalidArgument("Пустой фрагмент");
                if (f.Payload.Length > limits.Value.MaxFragmentBytes)
                    throw AppException.InvalidArgument($"Фрагмент больше {limits.Value.MaxFragmentBytes} байт");
                if (f.ContentType is not (MessageContentType.Text or MessageContentType.File))
                    throw AppException.InvalidArgument("Не указан тип содержимого (текст или файл)");
                if (f.Iv.Length > MaxIvBytes)
                    throw AppException.InvalidArgument($"iv длиннее {MaxIvBytes} байт");
                if (f.FileName.Length > MaxFileNameLength)
                    throw AppException.InvalidArgument($"Имя файла длиннее {MaxFileNameLength} символов");
                break;

            case FragmentKind.Abort:
                break;

            default:
                throw AppException.InvalidArgument("Не указан тип фрагмента (DATA или ABORT)");
        }
    }

    private static Guid ParseGuid(string? value, string field)
        => Guid.TryParse(value, out var id)
            ? id
            : throw AppException.InvalidArgument($"Некорректное значение поля {field}");
}
