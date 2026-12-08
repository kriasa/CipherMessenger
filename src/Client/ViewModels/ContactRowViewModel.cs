using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using src.Contracts;

namespace src.Client.ViewModels;

public sealed partial class ContactRowViewModel(ContactInfo info, ContactsViewModel owner) : ObservableObject
{
    public Guid UserId { get; } = Guid.Parse(info.UserId);

    public string Login { get; } = info.Login;

    public string Initial { get; } = info.Login.Length > 0 ? info.Login[..1].ToUpperInvariant() : "?";

    public string Since { get; } = info.SinceUtc.ToDateTime().ToLocalTime().ToString("dd.MM.yyyy HH:mm", System.Globalization.CultureInfo.InvariantCulture);

    [RelayCommand]
    private Task AcceptAsync() => owner.RespondAsync(UserId, accept: true);

    [RelayCommand]
    private Task DeclineAsync() => owner.RespondAsync(UserId, accept: false);

    [RelayCommand]
    private void CreateRoom() => owner.StartCreateRoom(UserId, Login);

    [RelayCommand]
    private Task RemoveAsync() => owner.RemoveAsync(UserId);
}
