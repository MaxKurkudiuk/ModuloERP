using ERP.Core.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace ERP.Core.Data.Configurations;

public class OutboxMessageConfiguration : IEntityTypeConfiguration<OutboxMessage>
{
    public void Configure(EntityTypeBuilder<OutboxMessage> entity)
    {
        entity.HasKey(e => e.Id);

        entity.Property(e => e.Type)
            .HasMaxLength(200)
            .IsRequired();

        // Payload is unbounded text: an order event with many lines must fit.
        entity.Property(e => e.Payload)
            .IsRequired();

        entity.Property(e => e.Error)
            .HasMaxLength(2000);

        entity.Property(e => e.Retries)
            .HasDefaultValue(0);

        entity.Property(e => e.MaxRetries)
            .HasDefaultValue(5);

        // The processor polls for ProcessedAt IS NULL ordered by OccurredAt;
        // DESC puts NULLs first in PostgreSQL, so this index serves both the
        // pending scan and the archive cleanup (oldest processed first).
        entity.HasIndex(e => e.ProcessedAt)
            .IsDescending();

        entity.HasIndex(e => e.OccurredAt);
    }
}
