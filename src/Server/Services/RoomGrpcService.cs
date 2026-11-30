using Google.Protobuf;
using Google.Protobuf.WellKnownTypes;
using Grpc.Core;
using src.Contracts;
using src.Server.Application;
using src.Server.Data.Entities;
using src.Server.Security;

namespace src.Server.Services;

/// <summary>Тонкий gRPC-слой: разбирает запрос, вызывает <see cref="RoomManager"/>, собирает ответ.</summary>
public sealed class RoomGrpcService(RoomManager rooms) : RoomService.RoomServiceBase
{
    public override async Task<RoomInfo> CreateRoom(CreateRoomRequest request, ServerCallContext context)
    {
        var me = context.GetUserId();
        var room = await rooms.CreateAsync(
            me,
            GrpcParsing.ParseGuid(request.PeerUserId, "peer_user_id"),
            ToSpec(request.Cipher),
            ToDh(request.Dh),
            context.CancellationToken);
        return ToInfo(room, me);
    }

    public override async Task<RoomInfo> JoinRoom(RoomIdRequest request, ServerCallContext context)
    {
        var me = context.GetUserId();
        var room = await rooms.JoinAsync(me, GrpcParsing.ParseGuid(request.RoomId, "room_id"), context.CancellationToken);
        return ToInfo(room, me);
    }

    public override async Task<LeaveRoomReply> LeaveRoom(RoomIdRequest request, ServerCallContext context)
    {
        await rooms.LeaveAsync(context.GetUserId(), GrpcParsing.ParseGuid(request.RoomId, "room_id"), context.CancellationToken);
        return new LeaveRoomReply();
    }

    public override async Task<CloseRoomReply> CloseRoom(RoomIdRequest request, ServerCallContext context)
    {
        await rooms.CloseAsync(context.GetUserId(), GrpcParsing.ParseGuid(request.RoomId, "room_id"), context.CancellationToken);
        return new CloseRoomReply();
    }

    public override async Task<RoomInfo> SubmitDhPublic(SubmitDhPublicRequest request, ServerCallContext context)
    {
        var me = context.GetUserId();
        var room = await rooms.SubmitDhPublicAsync(
            me,
            GrpcParsing.ParseGuid(request.RoomId, "room_id"),
            request.KeyEpoch,
            request.PublicValue.ToByteArray(),
            context.CancellationToken);
        return ToInfo(room, me);
    }

    public override async Task<RoomInfo> RestartKeyExchange(RoomIdRequest request, ServerCallContext context)
    {
        var me = context.GetUserId();
        var room = await rooms.RestartKeyExchangeAsync(me, GrpcParsing.ParseGuid(request.RoomId, "room_id"), context.CancellationToken);
        return ToInfo(room, me);
    }

    public override async Task<RoomInfo> GetRoom(RoomIdRequest request, ServerCallContext context)
    {
        var me = context.GetUserId();
        var room = await rooms.GetAsync(me, GrpcParsing.ParseGuid(request.RoomId, "room_id"), context.CancellationToken);
        return ToInfo(room, me);
    }

    public override async Task<ListRoomsReply> ListRooms(ListRoomsRequest request, ServerCallContext context)
    {
        var me = context.GetUserId();
        var list = await rooms.ListAsync(me, request.IncludeClosed, context.CancellationToken);

        var reply = new ListRoomsReply();
        reply.Rooms.AddRange(list.Select(r => ToInfo(r, me)));
        return reply;
    }

    // ---- Преобразование proto <-> модель ----

    /// <summary>oneof из запроса -> плоские параметры. Саму проверку значений делает <see cref="CipherSpecValidator"/>.</summary>
    private static CipherSpec ToSpec(CipherSettings? c)
    {
        if (c is null) throw AppException.InvalidArgument("Не заданы параметры шифрования");

        return c.AlgorithmParametersCase switch
        {
            CipherSettings.AlgorithmParametersOneofCase.Rc5
                => new CipherSpec(RoomAlgorithm.Rc5, c.Mode, c.Padding,
                    (int)c.Rc5.KeySizeBytes, (int)c.Rc5.WordSizeBits, (int)c.Rc5.Rounds),
            CipherSettings.AlgorithmParametersOneofCase.Twofish
                => new CipherSpec(RoomAlgorithm.Twofish, c.Mode, c.Padding,
                    (int)c.Twofish.KeySizeBytes, null, null),
            _ => throw AppException.InvalidArgument("Не выбран алгоритм шифрования: задайте параметры rc5 или twofish")
        };
    }

    private static DhSpec? ToDh(RoomDhParameters? dh)
        => dh is null ? null : new DhSpec(dh.P.ToByteArray(), dh.G.ToByteArray());

    private static RoomInfo ToInfo(Room room, Guid me)
    {
        var mine = room.Members.First(m => m.UserId == me);
        var peer = room.Members.First(m => m.UserId != me);

        var info = new RoomInfo
        {
            RoomId = room.Id.ToString(),
            State = room.Status == RoomStatus.Open ? RoomState.Open : RoomState.Closed,
            Cipher = ToSettings(room),
            CreatorUserId = room.CreatorId.ToString(),
            Dh = new RoomDhParameters
            {
                P = ByteString.CopyFrom(room.DhPrime),
                G = ByteString.CopyFrom(room.DhGenerator)
            },
            KeyEpoch = (uint)room.KeyEpoch,
            Me = ToMember(mine),
            Peer = ToMember(peer),
            CreatedAtUtc = ToTimestamp(room.CreatedAtUtc)
        };
        if (room.ClosedAtUtc is { } closed) info.ClosedAtUtc = ToTimestamp(closed);
        return info;
    }

    private static CipherSettings ToSettings(Room room)
    {
        var settings = new CipherSettings { Mode = room.Mode, Padding = room.Padding };
        switch (room.Algorithm)
        {
            case RoomAlgorithm.Rc5:
                settings.Rc5 = new Rc5Settings
                {
                    KeySizeBytes = (uint)room.KeySizeBytes,
                    WordSizeBits = (uint)(room.Rc5WordBits ?? 0),
                    Rounds = (uint)(room.Rc5Rounds ?? 0)
                };
                break;
            case RoomAlgorithm.Twofish:
                settings.Twofish = new TwofishSettings { KeySizeBytes = (uint)room.KeySizeBytes };
                break;
        }
        return settings;
    }

    private static RoomMemberInfo ToMember(RoomMember m) => new()
    {
        UserId = m.UserId.ToString(),
        Login = m.User.Login,
        Connected = m.IsConnected,
        DhPublic = m.DhPublicValue is { } value ? ByteString.CopyFrom(value) : ByteString.Empty
    };

    private static Timestamp ToTimestamp(DateTime utc) => Timestamp.FromDateTime(DateTime.SpecifyKind(utc, DateTimeKind.Utc));
}
