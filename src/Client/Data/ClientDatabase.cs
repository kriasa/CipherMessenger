using Microsoft.EntityFrameworkCore;

namespace src.Client.Data;

public sealed class ClientDatabase(IDbContextFactory<ClientDbContext> factory)
{
    public void EnsureCreated()
    {
        using var db = factory.CreateDbContext();
        db.Database.EnsureCreated();
    }
}
