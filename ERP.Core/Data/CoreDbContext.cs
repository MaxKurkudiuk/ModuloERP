using ERP.Core.Entities;
using MassTransit;
using Microsoft.EntityFrameworkCore;

namespace ERP.Core.Data;

/// <summary>
/// Database context for shared core tables (users, universal catalog items).
/// Entity mappings live in <c>ERP.Core.Data.Configurations</c>.
/// </summary>
public class CoreDbContext : DbContext
{
    public CoreDbContext(DbContextOptions<CoreDbContext> options)
        : base(options)
    {
    }

    public DbSet<User> Users { get; set; }
    public DbSet<CoreItem> Items { get; set; }

    // Stage 23: transactional outbox. Rows are written with the business change
    // and published after the commit by the OutboxProcessor.
    public DbSet<OutboxMessage> OutboxMessages { get; set; }

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        base.OnModelCreating(modelBuilder);
        modelBuilder.HasDefaultSchema("core");
        modelBuilder.ApplyConfigurationsFromAssembly(typeof(CoreDbContext).Assembly);

        // Stage 30 (Крок 4): MassTransit bus outbox entities (OutboxMessage,
        // OutboxState, InboxState) in the core schema; the Stage 23 journal
        // above stays as the historical/emergency log until Stage 34+.
        modelBuilder.AddTransactionalOutboxEntities();
    }
}
