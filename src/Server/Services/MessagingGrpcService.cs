using Grpc.Core;
using src.Contracts;
using src.Server.Application;
using src.Server.Security;

namespace src.Server.Services;

public sealed class MessagingGrpcService(MessageManager messages) : MessagingService.MessagingServiceBase
{
    public override async Task<SendFragmentReply> SendFragment(FragmentMessage request, ServerCallContext context)
    {
        await messages.SendAsync(context.GetUserId(), context.GetLogin(), request, context.CancellationToken);
        return new SendFragmentReply();
    }

    public override async Task Receive(
        ReceiveRequest request, IServerStreamWriter<FragmentMessage> responseStream, ServerCallContext context)
    {
        var roomId = GrpcParsing.ParseGuid(request.RoomId, "room_id");

        await messages.ReceiveAsync(
            context.GetUserId(),
            roomId,
            (message, _) => responseStream.WriteAsync(message),
            context.CancellationToken);
    }
}
