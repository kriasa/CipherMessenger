using Microsoft.EntityFrameworkCore;
using src.Contracts;
using src.Server.Data;
using src.Server.Data.Entities;
using src.Server.Events;
using src.Server.Messaging;

namespace src.Server.Application;

public sealed record CipherSpec(
    RoomAlgorithm Algorithm,
    RoomCipherMode Mode,
    RoomPaddingMode Padding,
    int KeySizeBytes,
    int? Rc5WordBits,
    int? Rc5Rounds);

public sealed record DhSpec(byte[] P, byte[] G);

public sealed class RoomManager(
    ChatDbContext db,
    IFragmentBroker broker,
    ReceiveRegistry registry,
    IEventHub hub,
    TimeProvider time,
    ILogger<RoomManager> logger)
{
    public async Task<Room> CreateAsync(Guid me, Guid peerId, CipherSpec cipher, DhSpec? dh, CancellationToken ct)
    {
        if (peerId == me) throw AppException.InvalidArgument("Нельзя создать чат с самим собой");

        CipherSpecValidator.Validate(cipher);
        var dhSpec = DhValidator.ValidateParameters(dh);

        var (a, b) = ContactLink.OrderPair(me, peerId);
        var isContact = await db.ContactLinks.AsNoTracking().AnyAsync(
            c => c.UserAId == a && c.UserBId == b && c.Status == ContactLinkStatus.Accepted, ct);
        if (!isContact)
            throw AppException.FailedPrecondition("Секретный чат можно создать только с подтверждённым контактом");

        var room = new Room
        {
            CreatorId = me,
            Status = RoomStatus.Open,
            Algorithm = cipher.Algorithm,
            Mode = cipher.Mode,
            Padding = cipher.Padding,
            KeySizeBytes = cipher.KeySizeBytes,
            Rc5WordBits = cipher.Rc5WordBits,
            Rc5Rounds = cipher.Rc5Rounds,
            DhPrime = dhSpec.P,
            DhGenerator = dhSpec.G,
            CreatedAtUtc = time.GetUtcNow().UtcDateTime,
            Members =
            {
                new RoomMember { UserId = me },
                new RoomMember { UserId = peerId }
            }
        };
        db.Rooms.Add(room);
        await db.SaveChangesAsync(ct);

        logger.LogInformation("Создана комната {Room}: {Creator} и {Peer}, {Algorithm}/{Mode}/{Padding}",
            room.Id, me, peerId, room.Algorithm, room.Mode, room.Padding);

        var created = await LoadAsync(room.Id, me, ct);
        Notify(peerId, EventKind.RoomCreated, me, LoginOf(created, me), created.Id);
        return created;
    }

    public async Task<Room> JoinAsync(Guid me, Guid roomId, CancellationToken ct)
    {
        var room = await LoadAsync(roomId, me, ct);
        EnsureOpen(room);

        var now = time.GetUtcNow().UtcDateTime;
        await db.RoomMembers
            .Where(m => m.RoomId == room.Id && m.UserId == me)
            .ExecuteUpdateAsync(s => s
                .SetProperty(m => m.IsConnected, true)
                .SetProperty(m => m.JoinedAtUtc, (DateTime?)now), ct);

        var wasConnected = room.Members.First(m => m.UserId == me).IsConnected;
        var joined = await LoadAsync(room.Id, me, ct);
        if (!wasConnected) Notify(PeerOf(joined, me), EventKind.PeerJoined, me, LoginOf(joined, me), joined.Id);
        return joined;
    }

    public async Task LeaveAsync(Guid me, Guid roomId, CancellationToken ct)
    {
        var room = await LoadAsync(roomId, me, ct);

        var now = time.GetUtcNow().UtcDateTime;
        await db.RoomMembers
            .Where(m => m.RoomId == room.Id && m.UserId == me && m.IsConnected)
            .ExecuteUpdateAsync(s => s
                .SetProperty(m => m.IsConnected, false)
                .SetProperty(m => m.LeftAtUtc, (DateTime?)now), ct);

        if (room.Members.First(m => m.UserId == me).IsConnected)
            Notify(PeerOf(room, me), EventKind.PeerLeft, me, LoginOf(room, me), room.Id);
    }

    public async Task CloseAsync(Guid me, Guid roomId, CancellationToken ct)
    {
        var room = await LoadAsync(roomId, me, ct);
        await CloseRoomsAsync([room.Id], me, ct);
    }

    public Task<Room> GetAsync(Guid me, Guid roomId, CancellationToken ct) => LoadAsync(roomId, me, ct);

    public async Task<IReadOnlyList<Room>> ListAsync(Guid me, bool includeClosed, CancellationToken ct)
        => await db.Rooms
            .AsNoTracking()
            .Include(r => r.Members).ThenInclude(m => m.User)
            .Where(r => r.Members.Any(m => m.UserId == me) && (includeClosed || r.Status == RoomStatus.Open))
            .OrderByDescending(r => r.CreatedAtUtc)
            .ToListAsync(ct);

    public async Task<Room> SubmitDhPublicAsync(Guid me, Guid roomId, uint keyEpoch, byte[] publicValue, CancellationToken ct)
    {
        var room = await LoadAsync(roomId, me, ct);
        EnsureOpen(room);
        if (keyEpoch != (uint)room.KeyEpoch)
            throw AppException.FailedPrecondition("Обмен ключами был перезапущен: обновите состояние комнаты и повторите");

        var normalized = DhValidator.ValidatePublicValue(publicValue, room.DhPrime);
        var epoch = room.KeyEpoch;

        var updated = await db.RoomMembers
            .Where(m => m.RoomId == room.Id && m.UserId == me
                        && m.DhPublicValue == null
                        && m.Room.KeyEpoch == epoch
                        && m.Room.Status == RoomStatus.Open)
            .ExecuteUpdateAsync(s => s.SetProperty(m => m.DhPublicValue, normalized), ct);

        if (updated == 0)
        {
            var current = await LoadAsync(room.Id, me, ct);
            var alreadySent = current.KeyEpoch == epoch && current.Members.First(m => m.UserId == me).DhPublicValue is not null;
            throw alreadySent
                ? AppException.AlreadyExists("Вы уже отправили открытое значение в этой эпохе")
                : AppException.Aborted("Состояние комнаты изменилось, повторите запрос");
        }

        var submitted = await LoadAsync(room.Id, me, ct);
        Notify(PeerOf(submitted, me), EventKind.PeerDhPublic, me, LoginOf(submitted, me), submitted.Id, submitted.KeyEpoch);
        return submitted;
    }

    public async Task<Room> RestartKeyExchangeAsync(Guid me, Guid roomId, CancellationToken ct)
    {
        var room = await LoadAsync(roomId, me, ct);
        EnsureOpen(room);

        await using (var tx = await db.Database.BeginTransactionAsync(ct))
        {
            await db.Rooms
                .Where(r => r.Id == room.Id && r.Status == RoomStatus.Open)
                .ExecuteUpdateAsync(s => s.SetProperty(r => r.KeyEpoch, r => r.KeyEpoch + 1), ct);

            await db.RoomMembers
                .Where(m => m.RoomId == room.Id)
                .ExecuteUpdateAsync(s => s.SetProperty(m => m.DhPublicValue, (byte[]?)null), ct);

            await tx.CommitAsync(ct);
        }

        logger.LogInformation("Обмен ключами перезапущен в комнате {Room} пользователем {User}", room.Id, me);

        var restarted = await LoadAsync(room.Id, me, ct);
        Notify(PeerOf(restarted, me), EventKind.KeyExchangeRestarted, me, LoginOf(restarted, me), restarted.Id, restarted.KeyEpoch);
        return restarted;
    }

    public async Task<int> CloseOpenRoomsBetweenAsync(Guid x, Guid y, CancellationToken ct)
    {
        var ids = await db.Rooms
            .Where(r => r.Status == RoomStatus.Open
                        && r.Members.Any(m => m.UserId == x)
                        && r.Members.Any(m => m.UserId == y))
            .Select(r => r.Id)
            .ToListAsync(ct);

        return await CloseRoomsAsync(ids, x, ct);
    }

    private async Task<int> CloseRoomsAsync(IEnumerable<Guid> roomIds, Guid actorId, CancellationToken ct)
    {
        var ids = roomIds.Distinct().ToList();
        if (ids.Count == 0) return 0;

        var now = time.GetUtcNow().UtcDateTime;
        await using var tx = await db.Database.BeginTransactionAsync(ct);

        var openIds = await db.Rooms
            .Where(r => ids.Contains(r.Id) && r.Status == RoomStatus.Open)
            .Select(r => r.Id)
            .ToListAsync(ct);

        var closed = await db.Rooms
            .Where(r => ids.Contains(r.Id) && r.Status == RoomStatus.Open)
            .ExecuteUpdateAsync(s => s
                .SetProperty(r => r.Status, RoomStatus.Closed)
                .SetProperty(r => r.ClosedAtUtc, (DateTime?)now), ct);

        await db.RoomMembers
            .Where(m => ids.Contains(m.RoomId) && m.IsConnected)
            .ExecuteUpdateAsync(s => s
                .SetProperty(m => m.IsConnected, false)
                .SetProperty(m => m.LeftAtUtc, (DateTime?)now), ct);

        await tx.CommitAsync(ct);

        if (closed > 0) logger.LogInformation("Закрыто комнат: {Count}", closed);

        var members = await CleanUpMessagingAsync(ids, ct);

        foreach (var (roomId, userId) in members)
            if (openIds.Contains(roomId) && userId != actorId)
                Notify(userId, EventKind.RoomClosed, actorId, null, roomId);

        return closed;
    }

    private async Task<List<(Guid RoomId, Guid UserId)>> CleanUpMessagingAsync(List<Guid> roomIds, CancellationToken ct)
    {
        foreach (var id in roomIds) registry.CancelRoom(id);

        var members = await db.RoomMembers.AsNoTracking()
            .Where(m => roomIds.Contains(m.RoomId))
            .Select(m => new { m.RoomId, m.UserId })
            .ToListAsync(ct);

        foreach (var room in members.GroupBy(m => m.RoomId))
        {
            try
            {
                await broker.DeleteRoomQueuesAsync(room.Key, room.Select(m => m.UserId).ToList(), ct);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                logger.LogWarning(ex, "Не удалось удалить очереди комнаты {Room}", room.Key);
            }
        }

        return members.Select(m => (m.RoomId, m.UserId)).ToList();
    }

    private async Task<Room> LoadAsync(Guid roomId, Guid me, CancellationToken ct)
    {
        var room = await db.Rooms
            .AsNoTracking()
            .Include(r => r.Members).ThenInclude(m => m.User)
            .FirstOrDefaultAsync(r => r.Id == roomId && r.Members.Any(m => m.UserId == me), ct);

        return room ?? throw AppException.NotFound("Комната не найдена");
    }

    private static Guid PeerOf(Room room, Guid me) => room.Members.First(m => m.UserId != me).UserId;

    private static string LoginOf(Room room, Guid userId) => room.Members.First(m => m.UserId == userId).User.Login;

    private void Notify(
        Guid recipientId, EventKind kind, Guid? userId = null, string? login = null, Guid? roomId = null, int keyEpoch = 0)
        => hub.Publish(recipientId, new AppEvent(kind, time.GetUtcNow().UtcDateTime, userId, login, roomId, keyEpoch));

    private static void EnsureOpen(Room room)
    {
        if (room.Status != RoomStatus.Open) throw AppException.FailedPrecondition("Комната закрыта");
    }
}
