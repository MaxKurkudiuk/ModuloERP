using ERP.Modules.Purchasing.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace ERP.Modules.Purchasing.Data.Configurations;

public class ReorderRuleConfiguration : IEntityTypeConfiguration<ReorderRule>
{
    public void Configure(EntityTypeBuilder<ReorderRule> entity)
    {
        entity.Property(e => e.CreatedAt)
            .HasColumnType("timestamp with time zone");

        entity.Property(e => e.UpdatedAt)
            .HasColumnType("timestamp with time zone");

        // One priority supplier per (warehouse, item) pair.
        entity.HasIndex(e => new { e.WarehouseId, e.ItemId })
            .IsUnique();

        entity.HasIndex(e => e.SupplierId);
        entity.HasIndex(e => e.IsActive);
    }
}
