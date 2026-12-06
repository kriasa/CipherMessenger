namespace src.Client.Data;

public sealed class StoredMessage
{
    public Guid Id { get; set; }

    public Guid RoomId { get; set; }

    public bool IsMine { get; set; }

    public string SenderLogin { get; set; } = "";

    public DateTime SentAtUtc { get; set; }

    public string Text { get; set; } = "";
}
