using Microsoft.EntityFrameworkCore;

namespace src.Client.Data;

public sealed class ClientDbContext(DbContextOptions<ClientDbContext> options) : DbContext(options)
{
    public DbSet<AppSetting> Settings => Set<AppSetting>();

    public DbSet<StoredMessage> Messages => Set<StoredMessage>();

    public DbSet<StoredRoomKey> RoomKeys => Set<StoredRoomKey>();

    public DbSet<PendingMessage> PendingMessages => Set<PendingMessage>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<AppSetting>(e =>
        {
            e.ToTable("settings");
            e.HasKey(x => x.Key);
            e.Property(x => x.Key).HasMaxLength(100);
        });

        modelBuilder.Entity<StoredMessage>(e =>
        {
            e.ToTable("messages");
            e.HasKey(x => x.Id);
            e.HasIndex(x => new { x.RoomId, x.SentAtUtc });
        });

        modelBuilder.Entity<StoredRoomKey>(e =>
        {
            e.ToTable("room_keys");
            e.HasKey(x => new { x.RoomId, x.Epoch });
        });

        modelBuilder.Entity<PendingMessage>(e =>
        {
            e.ToTable("pending_messages");
            e.HasKey(x => x.Id);
            e.HasIndex(x => x.RoomId);
        });
    }
}

public sealed class AppSetting
{
    public string Key { get; set; } = "";
    public string Value { get; set; } = "";
}
