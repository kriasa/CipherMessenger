using Google.Protobuf;
using src.Client.Network;
using src.Contracts;

namespace src.Client.Services;

public sealed class RoomBook(ServerConnection connection)
{
    private static DateTime Deadline => DateTime.UtcNow.AddSeconds(10);

    private RoomService.RoomServiceClient Client => connection.Client<RoomService.RoomServiceClient>();

    public async Task<RoomInfo> CreateAsync(
        Guid peerId, CipherSettings cipher, RoomDhParameters dh, CancellationToken ct = default)
        => await Client.CreateRoomAsync(
            new CreateRoomRequest { PeerUserId = peerId.ToString(), Cipher = cipher, Dh = dh },
            deadline: Deadline, cancellationToken: ct);

    public async Task<IReadOnlyList<RoomInfo>> ListAsync(CancellationToken ct = default)
    {
        var reply = await Client.ListRoomsAsync(new ListRoomsRequest(), deadline: Deadline, cancellationToken: ct);
        return reply.Rooms;
    }

    public async Task<RoomInfo> GetAsync(Guid roomId, CancellationToken ct = default)
        => await Client.GetRoomAsync(Request(roomId), deadline: Deadline, cancellationToken: ct);

    public async Task<RoomInfo> JoinAsync(Guid roomId, CancellationToken ct = default)
        => await Client.JoinRoomAsync(Request(roomId), deadline: Deadline, cancellationToken: ct);

    public async Task LeaveAsync(Guid roomId, CancellationToken ct = default)
        => await Client.LeaveRoomAsync(Request(roomId), deadline: Deadline, cancellationToken: ct);

    public async Task CloseAsync(Guid roomId, CancellationToken ct = default)
        => await Client.CloseRoomAsync(Request(roomId), deadline: Deadline, cancellationToken: ct);

    public async Task<RoomInfo> SubmitDhPublicAsync(
        Guid roomId, uint keyEpoch, ByteString publicValue, CancellationToken ct = default)
        => await Client.SubmitDhPublicAsync(
            new SubmitDhPublicRequest { RoomId = roomId.ToString(), KeyEpoch = keyEpoch, PublicValue = publicValue },
            deadline: Deadline, cancellationToken: ct);

    public async Task<RoomInfo> RestartKeyExchangeAsync(Guid roomId, CancellationToken ct = default)
        => await Client.RestartKeyExchangeAsync(Request(roomId), deadline: Deadline, cancellationToken: ct);

    private static RoomIdRequest Request(Guid roomId) => new() { RoomId = roomId.ToString() };
}
