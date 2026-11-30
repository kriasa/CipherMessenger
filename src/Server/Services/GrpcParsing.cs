using src.Server.Application;

namespace src.Server.Services;

/// <summary>Разбор полей запросов в gRPC-слое.</summary>
internal static class GrpcParsing
{
    public static Guid ParseGuid(string? value, string field)
        => Guid.TryParse(value, out var id)
            ? id
            : throw AppException.InvalidArgument($"Некорректное значение поля {field}");
}
