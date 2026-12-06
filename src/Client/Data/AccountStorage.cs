using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using src.Client.Infrastructure;

namespace src.Client.Data;

public sealed class AccountStorage : IDisposable
{
    private readonly object _gate = new();
    private FileStream? _lock;
    private DbContextOptions<ClientDbContext>? _options;

    public Guid? CurrentUserId { get; private set; }

    public bool IsOpen => CurrentUserId is not null;

    public bool TryOpen(Guid userId)
    {
        lock (_gate)
        {
            if (CurrentUserId == userId) return true;
            Close();

            var directory = ClientPaths.AccountDirectory(userId);
            Directory.CreateDirectory(directory);

            FileStream gate;
            try
            {
                gate = new FileStream(
                    Path.Combine(directory, "account.lock"), FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
            }
            catch (IOException)
            {
                return false;
            }

            try
            {
                var options = new DbContextOptionsBuilder<ClientDbContext>()
                    .UseSqlite($"Data Source={Path.Combine(directory, "client.db")}")
                    .Options;

                // EnsureCreated не обновляет существующую схему: при её изменении удалите client.db аккаунта.
                using (var db = new ClientDbContext(options))
                {
                    db.Database.EnsureCreated();
                    EnsureNewerTables(db);
                }

                _lock = gate;
                _options = options;
                CurrentUserId = userId;
                return true;
            }
            catch
            {
                gate.Dispose();
                throw;
            }
        }
    }

    /// <summary>
    /// EnsureCreated не добавляет таблицы в уже существующую базу, поэтому таблицы, появившиеся позже первой версии
    /// схемы, создаём здесь (IF NOT EXISTS). Так базы аккаунтов не приходится удалять при обновлении клиента.
    /// </summary>
    private static void EnsureNewerTables(ClientDbContext db)
    {
        db.Database.ExecuteSqlRaw(
            """
            CREATE TABLE IF NOT EXISTS "messages" (
                "Id" TEXT NOT NULL CONSTRAINT "PK_messages" PRIMARY KEY,
                "RoomId" TEXT NOT NULL,
                "IsMine" INTEGER NOT NULL,
                "SenderLogin" TEXT NOT NULL,
                "SentAtUtc" TEXT NOT NULL,
                "Text" TEXT NOT NULL
            )
            """);
        db.Database.ExecuteSqlRaw(
            """CREATE INDEX IF NOT EXISTS "IX_messages_RoomId_SentAtUtc" ON "messages" ("RoomId", "SentAtUtc")""");

        // Столбцы, добавленные позже. У только что созданной базы они уже есть — тогда SQLite ответит «duplicate column».
        foreach (var column in new[] { "\"FileName\" TEXT NULL", "\"FilePath\" TEXT NULL", "\"FileSize\" INTEGER NULL" })
        {
            try
            {
                db.Database.ExecuteSqlRaw($"ALTER TABLE \"messages\" ADD COLUMN {column}");
            }
            catch (SqliteException ex) when (ex.Message.Contains("duplicate column", StringComparison.OrdinalIgnoreCase))
            {
            }
        }
    }

    public void Close()
    {
        lock (_gate)
        {
            if (CurrentUserId is null) return;

            _options = null;
            CurrentUserId = null;
            _lock?.Dispose();
            _lock = null;

            // Пул соединений SQLite держит файл открытым даже после Dispose контекста.
            SqliteConnection.ClearAllPools();
        }
    }

    /// <summary>Занят ли аккаунт другим окном (или другим процессом).</summary>
    public bool IsOpenInAnotherWindow(Guid userId)
    {
        if (CurrentUserId == userId) return false;

        var path = Path.Combine(ClientPaths.AccountDirectory(userId), "account.lock");
        if (!File.Exists(path)) return false;

        try
        {
            using var probe = new FileStream(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
            return false;
        }
        catch (IOException)
        {
            return true;
        }
    }

    public ClientDbContext CreateDbContext()
        => new(_options ?? throw new InvalidOperationException("Аккаунт не открыт."));

    public void Dispose() => Close();
}
