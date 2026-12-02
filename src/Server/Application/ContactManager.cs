using Microsoft.EntityFrameworkCore;
using Npgsql;
using src.Server.Data;
using src.Server.Data.Entities;
using src.Server.Events;

namespace src.Server.Application;

public enum ContactState
{
    Accepted,
    Incoming,
    Outgoing
}

public sealed record ContactView(Guid UserId, string Login, ContactState State, DateTime SinceUtc);

public sealed class ContactManager(
    ChatDbContext db,
    RoomManager rooms,
    IEventHub hub,
    TimeProvider time,
    ILogger<ContactManager> logger)
{
    public async Task<ContactView> SendRequestAsync(Guid me, string myLogin, string login, CancellationToken ct)
    {
        login = login.Trim();
        if (login.Length == 0) throw AppException.InvalidArgument("Укажите логин");

        var normalized = login.ToLowerInvariant();
        var target = await db.Users.AsNoTracking()
            .Where(u => u.LoginNormalized == normalized)
            .Select(u => new { u.Id, u.Login })
            .FirstOrDefaultAsync(ct)
            ?? throw AppException.NotFound("Пользователь не найден");

        if (target.Id == me)
            throw AppException.InvalidArgument("Нельзя добавить в контакты самого себя");

        var (a, b) = ContactLink.OrderPair(me, target.Id);
        var existing = await db.ContactLinks.AsNoTracking()
            .Where(c => c.UserAId == a && c.UserBId == b)
            .Select(c => new { c.Status, c.RequesterId })
            .FirstOrDefaultAsync(ct);

        if (existing is not null)
        {
            throw existing switch
            {
                { Status: ContactLinkStatus.Accepted } => AppException.AlreadyExists("Этот пользователь уже в ваших контактах"),
                { RequesterId: var r } when r == me => AppException.AlreadyExists("Запрос этому пользователю уже отправлен"),
                _ => AppException.FailedPrecondition("Этот пользователь уже отправил вам запрос: примите его")
            };
        }

        var now = time.GetUtcNow().UtcDateTime;
        db.ContactLinks.Add(new ContactLink
        {
            UserAId = a,
            UserBId = b,
            RequesterId = me,
            Status = ContactLinkStatus.Pending,
            CreatedAtUtc = now
        });

        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateException ex) when (ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation })
        {
            throw AppException.AlreadyExists("Связь с этим пользователем уже существует");
        }

        logger.LogInformation("Запрос в контакты: {From} -> {To}", me, target.Id);
        Notify(target.Id, EventKind.ContactRequestReceived, me, myLogin);
        return new ContactView(target.Id, target.Login, ContactState.Outgoing, now);
    }
    public async Task<ContactView?> RespondAsync(Guid me, string myLogin, Guid otherId, bool accept, CancellationToken ct)
    {
        var other = await db.Users.AsNoTracking()
            .Where(u => u.Id == otherId)
            .Select(u => new { u.Id, u.Login })
            .FirstOrDefaultAsync(ct)
            ?? throw AppException.NotFound("Пользователь не найден");

        var (a, b) = ContactLink.OrderPair(me, otherId);
        var pending = db.ContactLinks.Where(c =>
            c.UserAId == a && c.UserBId == b && c.Status == ContactLinkStatus.Pending && c.RequesterId == otherId);

        if (!accept)
        {
            var deleted = await pending.ExecuteDeleteAsync(ct);
            if (deleted == 0) throw IncomingRequestNotFound();
            Notify(otherId, EventKind.ContactRequestDeclined, me, myLogin);
            return null;
        }

        var now = time.GetUtcNow().UtcDateTime;
        var updated = await pending.ExecuteUpdateAsync(s => s
            .SetProperty(c => c.Status, ContactLinkStatus.Accepted)
            .SetProperty(c => c.RespondedAtUtc, (DateTime?)now), ct);
        if (updated == 0) throw IncomingRequestNotFound();

        Notify(otherId, EventKind.ContactRequestAccepted, me, myLogin);
        return new ContactView(other.Id, other.Login, ContactState.Accepted, now);
    }
    public async Task RemoveAsync(Guid me, string myLogin, Guid otherId, CancellationToken ct)
    {
        var (a, b) = ContactLink.OrderPair(me, otherId);

        var previous = await db.ContactLinks.AsNoTracking()
            .Where(c => c.UserAId == a && c.UserBId == b)
            .Select(c => (ContactLinkStatus?)c.Status)
            .FirstOrDefaultAsync(ct);

        var deleted = await db.ContactLinks
            .Where(c => c.UserAId == a && c.UserBId == b
                        && (c.Status == ContactLinkStatus.Accepted || c.RequesterId == me))
            .ExecuteDeleteAsync(ct);

        if (deleted == 0) throw AppException.NotFound("Контакт не найден");

        var closedRooms = await rooms.CloseOpenRoomsBetweenAsync(me, otherId, ct);
        logger.LogInformation("Связь удалена: {Me} x {Other}, закрыто комнат: {Rooms}", me, otherId, closedRooms);

        Notify(otherId,previous == ContactLinkStatus.Pending ? EventKind.ContactRequestCancelled : EventKind.ContactRemoved, me, myLogin);
    }

    public async Task<IReadOnlyList<ContactView>> ListAsync(Guid me, CancellationToken ct)
    {
        var rows = await db.ContactLinks.AsNoTracking()
            .Where(c => c.UserAId == me || c.UserBId == me)
            .Select(c => new
            {
                OtherId = c.UserAId == me ? c.UserBId : c.UserAId,
                OtherLogin = c.UserAId == me ? c.UserB.Login : c.UserA.Login,
                c.Status,
                c.RequesterId,
                c.CreatedAtUtc,
                c.RespondedAtUtc
            })
            .ToListAsync(ct);

        return rows
            .OrderBy(r => r.OtherLogin, StringComparer.OrdinalIgnoreCase)
            .Select(r => r.Status == ContactLinkStatus.Accepted
                ? new ContactView(r.OtherId, r.OtherLogin, ContactState.Accepted, r.RespondedAtUtc ?? r.CreatedAtUtc)
                : new ContactView(r.OtherId, r.OtherLogin,
                    r.RequesterId == me ? ContactState.Outgoing : ContactState.Incoming, r.CreatedAtUtc))
            .ToList();
    }

    private void Notify(Guid recipientId, EventKind kind, Guid fromUserId, string fromLogin) => hub.Publish(recipientId, new AppEvent(kind, time.GetUtcNow().UtcDateTime, fromUserId, fromLogin));

    private static AppException IncomingRequestNotFound() => AppException.NotFound("Входящий запрос не найден или уже обработан");
}
