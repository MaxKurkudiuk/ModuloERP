using ERP.Modules.Analytics.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace ERP.Modules.Analytics.Data.Configurations;

public class StockMovementReadModelConfiguration : IEntityTypeConfiguration<StockMovementReadModel>
{
    public void Configure(EntityTypeBuilder<StockMovementReadModel> entity)
    {
        entity.ToTable("StockMovementReadModels");
        entity.HasKey(e => e.MovementId);

        // Mirrors inventory."StockMovements"."Id" so journal replays are idempotent.
        entity.Property(e => e.MovementId).ValueGeneratedNever();

        entity.Property(e => e.Type)
            .HasConversion<string>()
            .HasMaxLength(20);

        entity.Property(e => e.CreatedBy).IsRequired().HasMaxLength(256);
        entity.Property(e => e.CreatedAt).HasColumnType("timestamp with time zone");
        entity.Property(e => e.ProjectedAt).HasColumnType("timestamp with time zone");

        entity.Property(e => e.ItemCode).IsRequired().HasMaxLength(64);
        entity.Property(e => e.ItemName).IsRequired().HasMaxLength(200);

        entity.Property(e => e.SourceWarehouseName).IsRequired().HasMaxLength(200);
        entity.Property(e => e.TargetWarehouseName).HasMaxLength(200);

        entity.Property(e => e.Reference).HasMaxLength(100);

        entity.HasIndex(e => e.CreatedAt);
        entity.HasIndex(e => e.Type);
        entity.HasIndex(e => e.SourceWarehouseId);
        entity.HasIndex(e => e.TargetWarehouseId);
    }
}
