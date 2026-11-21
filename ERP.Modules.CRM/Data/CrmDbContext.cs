using ERP.Modules.CRM.Entities;
using Microsoft.EntityFrameworkCore;

namespace ERP.Modules.CRM.Data;

// Read/write context owning the `crm` schema (Stage 21).
// Cross-schema links (CustomerId on sales orders) are logical only — no FK
// between schemas. Sales is referenced read-only for reconciliation/metrics.
public class CrmDbContext(DbContextOptions<CrmDbContext> options) : DbContext(options)
{
    public DbSet<Customer> Customers { get; set; }
    public DbSet<CustomerInteraction> CustomerInteractions { get; set; }
    public DbSet<CustomerOrder> CustomerOrders { get; set; }
    public DbSet<LoyaltyAccount> LoyaltyAccounts { get; set; }
    public DbSet<LoyaltyTransaction> LoyaltyTransactions { get; set; }
    public DbSet<DiscountRule> DiscountRules { get; set; }

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        base.OnModelCreating(modelBuilder);
        modelBuilder.HasDefaultSchema("crm");

        // Stable customer numbering: CUS-000001, CUS-000002, ...
        // CustomerConfiguration uses this sequence as the Code column default.
        modelBuilder.HasSequence<int>("CustomerCodeSeq", "crm")
            .StartsAt(1);

        modelBuilder.ApplyConfigurationsFromAssembly(typeof(CrmDbContext).Assembly);
    }
}
