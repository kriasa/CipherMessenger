using src.Server.Application;

namespace src.Server.Services;

internal static class GrpcParsing
{
    public static Guid ParseGuid(string? value, string field)
        => Guid.TryParse(value, out var id)
            ? id
            : throw AppException.InvalidArgument($"Некорректное значение поля {field}");
}
