using Microsoft.EntityFrameworkCore;

namespace ERP.Modules.Finance.Data;

// Read/write context owning the `finance` schema (Stage 19).
// Cross-schema links (OrderId, ItemId, InvoiceId) are logical only — no FK between schemas.
public class FinanceDbContext(DbContextOptions<FinanceDbContext> options) : DbContext(options)
{
    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        base.OnModelCreating(modelBuilder);
        modelBuilder.HasDefaultSchema("finance");
        modelBuilder.ApplyConfigurationsFromAssembly(typeof(FinanceDbContext).Assembly);
    }
}
