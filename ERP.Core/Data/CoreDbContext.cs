using Microsoft.EntityFrameworkCore;

namespace ERP.Core.Data;

/// <summary>
/// Database context for shared core tables (users, authentication).
/// Entities will be added in Stage 2 (Core DB design).
/// </summary>
public class CoreDbContext : DbContext
{
    public CoreDbContext(DbContextOptions<CoreDbContext> options)
        : base(options)
    {
    }

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        base.OnModelCreating(modelBuilder);
        modelBuilder.HasDefaultSchema("core");
    }
}
