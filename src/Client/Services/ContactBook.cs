using src.Client.Network;
using src.Contracts;

namespace src.Client.Services;

public sealed class ContactBook(ServerConnection connection)
{
    private static DateTime Deadline => DateTime.UtcNow.AddSeconds(10);

    private ContactService.ContactServiceClient Client => connection.Client<ContactService.ContactServiceClient>();

    public async Task<IReadOnlyList<ContactInfo>> ListAsync(CancellationToken ct = default)
    {
        var reply = await Client.ListContactsAsync(new ListContactsRequest(), deadline: Deadline, cancellationToken: ct);
        return reply.Contacts;
    }

    public async Task SendRequestAsync(string login, CancellationToken ct = default)
        => await Client.SendRequestAsync(
            new SendContactRequestRequest { Login = login }, deadline: Deadline, cancellationToken: ct);

    public async Task RespondAsync(Guid userId, bool accept, CancellationToken ct = default)
        => await Client.RespondToRequestAsync(
            new RespondToContactRequestRequest { UserId = userId.ToString(), Accept = accept },
            deadline: Deadline, cancellationToken: ct);

    public async Task RemoveAsync(Guid userId, CancellationToken ct = default)
        => await Client.RemoveContactAsync(
            new RemoveContactRequest { UserId = userId.ToString() }, deadline: Deadline, cancellationToken: ct);
}
