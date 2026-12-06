namespace src.Client.Data;

public sealed class StoredRoomKey
{
    public Guid RoomId { get; set; }

    public uint Epoch { get; set; }

    public byte[] Key { get; set; } = [];

    public DateTime CreatedUtc { get; set; }
}

public sealed class PendingMessage
{
    public Guid Id { get; set; }

    public Guid RoomId { get; set; }

    public string SenderLogin { get; set; } = "";

    public DateTime SentAtUtc { get; set; }

    public uint KeyEpoch { get; set; }

    public byte[] Iv { get; set; } = [];

    public byte[] Ciphertext { get; set; } = [];
}
