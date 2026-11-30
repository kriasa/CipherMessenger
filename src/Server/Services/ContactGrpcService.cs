using Google.Protobuf.WellKnownTypes;
using Grpc.Core;
using src.Contracts;
using src.Server.Application;
using src.Server.Security;

namespace src.Server.Services;

/// <summary>Тонкий gRPC-слой: разбирает запрос, вызывает <see cref="ContactManager"/>, собирает ответ.</summary>
public sealed class ContactGrpcService(ContactManager contacts) : ContactService.ContactServiceBase
{
    public override async Task<SendContactRequestReply> SendRequest(SendContactRequestRequest request, ServerCallContext context)
    {
        var contact = await contacts.SendRequestAsync(context.GetUserId(), request.Login ?? "", context.CancellationToken);
        return new SendContactRequestReply { Contact = ToInfo(contact) };
    }

    public override async Task<RespondToContactRequestReply> RespondToRequest(RespondToContactRequestRequest request, ServerCallContext context)
    {
        var otherId = GrpcParsing.ParseGuid(request.UserId, "user_id");
        var contact = await contacts.RespondAsync(context.GetUserId(), otherId, request.Accept, context.CancellationToken);

        var reply = new RespondToContactRequestReply();
        if (contact is not null) reply.Contact = ToInfo(contact);
        return reply;
    }

    public override async Task<RemoveContactReply> RemoveContact(RemoveContactRequest request, ServerCallContext context)
    {
        var otherId = GrpcParsing.ParseGuid(request.UserId, "user_id");
        await contacts.RemoveAsync(context.GetUserId(), otherId, context.CancellationToken);
        return new RemoveContactReply();
    }

    public override async Task<ListContactsReply> ListContacts(ListContactsRequest request, ServerCallContext context)
    {
        var list = await contacts.ListAsync(context.GetUserId(), context.CancellationToken);

        var reply = new ListContactsReply();
        reply.Contacts.AddRange(list.Select(ToInfo));
        return reply;
    }

    private static ContactInfo ToInfo(ContactView c) => new()
    {
        UserId = c.UserId.ToString(),
        Login = c.Login,
        Status = c.State switch
        {
            ContactState.Accepted => ContactStatus.Accepted,
            ContactState.Incoming => ContactStatus.Incoming,
            ContactState.Outgoing => ContactStatus.Outgoing,
            _ => ContactStatus.Unspecified
        },
        SinceUtc = Timestamp.FromDateTime(DateTime.SpecifyKind(c.SinceUtc, DateTimeKind.Utc))
    };
}
