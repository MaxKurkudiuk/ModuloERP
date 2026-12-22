using ERP.Modules.Finance.Entities;
using MassTransit;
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

    // Stage 28 step 3: fiscal receipts (ПРРО) issued when an order moves to Paid.
    public DbSet<FiscalReceipt> FiscalReceipts { get; set; }

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        base.OnModelCreating(modelBuilder);
        modelBuilder.HasDefaultSchema("finance");
        modelBuilder.ApplyConfigurationsFromAssembly(typeof(FinanceDbContext).Assembly);

        // Stage 30 (Крок 4): MassTransit bus outbox entities in the finance schema.
        modelBuilder.AddTransactionalOutboxEntities();
    }
}
