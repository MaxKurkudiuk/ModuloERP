using ERP.Modules.Finance.Entities;
using Microsoft.EntityFrameworkCore;

namespace ERP.Modules.Finance.Data;

// Read/write context owning the `finance` schema (Stage 19).
// Cross-schema links (OrderId, ItemId, InvoiceId) are logical only — no FK between schemas.
public class FinanceDbContext(DbContextOptions<FinanceDbContext> options) : DbContext(options)
{
    public DbSet<Invoice> Invoices { get; set; }
    public DbSet<InvoiceItem> InvoiceItems { get; set; }
    public DbSet<FinancialTransaction> FinancialTransactions { get; set; }
    public DbSet<CurrencyRate> CurrencyRates { get; set; }

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        base.OnModelCreating(modelBuilder);
        modelBuilder.HasDefaultSchema("finance");
        modelBuilder.ApplyConfigurationsFromAssembly(typeof(FinanceDbContext).Assembly);
    }
}
