using ERP.Modules.Analytics.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace ERP.Modules.Analytics.Data.Configurations;

public class ProjectionCheckpointConfiguration : IEntityTypeConfiguration<ProjectionCheckpoint>
{
    // Deterministic seed timestamp so the initial migration is stable.
    private static readonly DateTime SeededAt =
        new(2026, 11, 29, 0, 0, 0, DateTimeKind.Utc);

    public void Configure(EntityTypeBuilder<ProjectionCheckpoint> entity)
    {
        entity.ToTable("ProjectionCheckpoints");
        entity.HasKey(e => e.Name);

        entity.Property(e => e.Name).HasMaxLength(100);
        entity.Property(e => e.LastSourceAt).HasColumnType("timestamp with time zone");
        entity.Property(e => e.LastSuccessAt).HasColumnType("timestamp with time zone");
        entity.Property(e => e.LastError).HasMaxLength(2000);
        entity.Property(e => e.UpdatedAt).HasColumnType("timestamp with time zone");

        // Every projection starts uninitialized; rebuild/backfill flips the flag
        // and records LastSuccessAt. Seed rows keep the status endpoint simple.
        entity.HasData(ProjectionNames.All.Select(name => new ProjectionCheckpoint
        {
            Name = name,
            IsInitialized = false,
            UpdatedAt = SeededAt,
        }).ToArray());
    }
}
