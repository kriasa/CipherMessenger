using Avalonia.Media.Imaging;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using src.Client.Infrastructure;
using src.Client.Services;
using src.Contracts;

namespace src.Client.ViewModels;

public sealed partial class RoomRowViewModel(RoomInfo info, MainViewModel owner) : ObservableObject
{
    public Guid RoomId { get; } = Guid.Parse(info.RoomId);

    public string PeerLogin { get; } = info.Peer.Login;

    public string Initial { get; } = info.Peer.Login.Length > 0 ? info.Peer.Login[..1].ToUpperInvariant() : "?";

    public Bitmap? Icon => AppIcons.Chat;

    public bool HasIcon => Icon is not null;

    public string Cipher { get; } = CipherDescription.Describe(info.Cipher);

    public string Status { get; } =
        (info.CreatorUserId == info.Me.UserId ? "создан вами" : "приглашение")
        + ", "
        + (info.Peer.Connected ? "собеседник в сети" : "собеседник не в сети");

    [RelayCommand]
    private void Open() => owner.OpenRoom(RoomId);

    [RelayCommand]
    private Task CloseAsync() => owner.CloseRoomAsync(RoomId);
}
