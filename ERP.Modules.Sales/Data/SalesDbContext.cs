using Microsoft.EntityFrameworkCore;

namespace ERP.Modules.Sales.Data;

/// <summary>
/// Database context for the Sales module (orders, order items).
/// Entities will be added in the Sales module stage.
/// </summary>
public class SalesDbContext : DbContext
{
    public SalesDbContext(DbContextOptions<SalesDbContext> options)
        : base(options)
    {
    }

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        base.OnModelCreating(modelBuilder);
        modelBuilder.HasDefaultSchema("sales");
    }
}
