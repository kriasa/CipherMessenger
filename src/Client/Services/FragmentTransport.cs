using Grpc.Core;
using src.Client.Network;
using src.Contracts;

namespace src.Client.Services;

public sealed class FragmentTransport(ServerConnection connection)
{
    private MessagingService.MessagingServiceClient Client => connection.Client<MessagingService.MessagingServiceClient>();

    public async Task SendAsync(FragmentMessage fragment, CancellationToken ct = default)
        => await Client.SendFragmentAsync(fragment, deadline: DateTime.UtcNow.AddSeconds(15), cancellationToken: ct);

    public AsyncServerStreamingCall<FragmentMessage> Receive(Guid roomId, CancellationToken ct)
        => Client.Receive(new ReceiveRequest { RoomId = roomId.ToString() }, cancellationToken: ct);
}
