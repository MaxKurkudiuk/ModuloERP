using ERP.Modules.Sales.Entities;
using MassTransit;
using Microsoft.EntityFrameworkCore;

namespace ERP.Modules.Sales.Data;

/// <summary>
/// Database context for the Sales module (orders, order items).
/// Entity mappings live in <c>ERP.Modules.Sales.Data.Configurations</c>.
/// </summary>
public class SalesDbContext : DbContext
{
    public SalesDbContext(DbContextOptions<SalesDbContext> options)
        : base(options)
    {
    }

    public DbSet<Order> Orders { get; set; }
    public DbSet<OrderItem> OrderItems { get; set; }

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        base.OnModelCreating(modelBuilder);
        modelBuilder.HasDefaultSchema("sales");
        modelBuilder.ApplyConfigurationsFromAssembly(typeof(SalesDbContext).Assembly);

        // Stage 30 (Крок 4): MassTransit bus outbox entities in the sales schema.
        modelBuilder.AddTransactionalOutboxEntities();
    }
}
