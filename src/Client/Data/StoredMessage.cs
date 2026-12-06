namespace src.Client.Data;

public sealed class StoredMessage
{
    public Guid Id { get; set; }
    public Guid RoomId { get; set; }
    public bool IsMine { get; set; }
    public string SenderLogin { get; set; } = "";
    public DateTime SentAtUtc { get; set; }
    public string Text { get; set; } = "";
    public string? FileName { get; set; }
    public string? FilePath { get; set; }
    public long? FileSize { get; set; }
    public string? FileStatus { get; set; }
}
