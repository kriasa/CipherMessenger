using Google.Protobuf.WellKnownTypes;
using Grpc.Core;
using Microsoft.AspNetCore.Authorization;
using src.Contracts;
using src.Server.Application;
using src.Server.Security;

namespace src.Server.Services;

/// <summary>Тонкий gRPC-слой: разбирает запрос, вызывает <see cref="AccountManager"/>, собирает ответ.</summary>
public sealed class AuthGrpcService(AccountManager accounts) : AuthService.AuthServiceBase
{
    [AllowAnonymous]
    public override async Task<RegisterReply> Register(RegisterRequest request, ServerCallContext context)
    {
        var user = await accounts.RegisterAsync(request.Login ?? "", request.Password ?? "", context.CancellationToken);
        return new RegisterReply { UserId = user.UserId.ToString(), Login = user.Login };
    }

    [AllowAnonymous]
    public override async Task<LoginReply> Login(LoginRequest request, ServerCallContext context)
    {
        var result = await accounts.LoginAsync(request.Login ?? "", request.Password ?? "", context.CancellationToken);
        return new LoginReply
        {
            Token = result.Token,
            ExpiresAtUtc = Timestamp.FromDateTime(DateTime.SpecifyKind(result.ExpiresAtUtc, DateTimeKind.Utc)),
            UserId = result.UserId.ToString(),
            Login = result.Login
        };
    }

    public override async Task<LogoutReply> Logout(LogoutRequest request, ServerCallContext context)
    {
        await accounts.LogoutAsync(context.GetSessionId(), context.CancellationToken);
        return new LogoutReply();
    }
}
