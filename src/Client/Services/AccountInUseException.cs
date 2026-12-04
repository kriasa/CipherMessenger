namespace src.Client.Services;

public sealed class AccountInUseException()
    : Exception("Этот аккаунт уже открыт в другом окне приложения.");
