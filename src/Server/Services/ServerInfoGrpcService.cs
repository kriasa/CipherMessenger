using System.Reflection;
using Google.Protobuf.WellKnownTypes;
using Grpc.Core;
using Microsoft.AspNetCore.Authorization;
using src.Contracts;
using src.Server.Data;
using src.Server.Messaging;

namespace src.Server.Services;

[AllowAnonymous]
public sealed class ServerInfoGrpcService(ChatDbContext db, IFragmentBroker broker) : ServerInfoService.ServerInfoServiceBase
{
    private static readonly string Version =
        Assembly.GetExecutingAssembly().GetName().Version?.ToString() ?? "unknown";

    public override async Task<GetInfoReply> GetInfo(GetInfoRequest request, ServerCallContext context)
    {
        var dbOk = false;
        try 
        { 
            dbOk = await db.Database.CanConnectAsync(context.CancellationToken); 
        }
        catch (Exception) when (!context.CancellationToken.IsCancellationRequested) { }

        var brokerOk = await broker.IsAvailableAsync(context.CancellationToken);

        return new GetInfoReply
        {
            Version = Version,
            ServerTimeUtc = Timestamp.FromDateTime(DateTime.UtcNow),
            DatabaseAvailable = dbOk,
            BrokerAvailable = brokerOk
        };
    }
}
