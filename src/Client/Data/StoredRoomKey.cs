namespace src.Client.Data;

public sealed class StoredRoomKey
{
    public Guid RoomId { get; set; }

    public uint Epoch { get; set; }

    public byte[] Key { get; set; } = [];
}
