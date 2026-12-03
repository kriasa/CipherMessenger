using Grpc.Core;

namespace src.Client.Network;

public static class GrpcErrorText
{
    public static string Describe(Exception ex) => ex switch
    {
        RpcException { StatusCode: StatusCode.Unavailable } => "Сервер недоступен. Проверьте адрес и что сервер запущен.",
        RpcException { StatusCode: StatusCode.DeadlineExceeded } => "Сервер не ответил вовремя.",
        RpcException { StatusCode: StatusCode.Cancelled } => "Операция отменена.",
        RpcException { Status.Detail: { Length: > 0 } detail } => detail,
        RpcException { StatusCode: StatusCode.Unauthenticated } => "Нужно войти заново.",
        RpcException e => $"Ошибка сервера ({e.StatusCode}).",
        OperationCanceledException => "Операция отменена.",
        _ => ex.Message
    };
}
