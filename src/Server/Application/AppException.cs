namespace src.Server.Application;

public enum ErrorKind
{
    InvalidArgument,
    Unauthenticated,
    NotFound,
    AlreadyExists,
    FailedPrecondition,
    Aborted,
    Unavailable
}

public sealed class AppException(ErrorKind kind, string message) : Exception(message)
{
    public ErrorKind Kind { get; } = kind;

    public static AppException InvalidArgument(string message) => new(ErrorKind.InvalidArgument, message);
    public static AppException Unauthenticated(string message) => new(ErrorKind.Unauthenticated, message);
    public static AppException NotFound(string message) => new(ErrorKind.NotFound, message);
    public static AppException AlreadyExists(string message) => new(ErrorKind.AlreadyExists, message);
    public static AppException FailedPrecondition(string message) => new(ErrorKind.FailedPrecondition, message);
    public static AppException Aborted(string message) => new(ErrorKind.Aborted, message);
    public static AppException Unavailable(string message) => new(ErrorKind.Unavailable, message);
}