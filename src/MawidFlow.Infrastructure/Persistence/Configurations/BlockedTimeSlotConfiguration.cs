using MawidFlow.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace MawidFlow.Infrastructure.Persistence.Configurations;

public sealed class BlockedTimeSlotConfiguration : IEntityTypeConfiguration<BlockedTimeSlot>
{
    public void Configure(EntityTypeBuilder<BlockedTimeSlot> builder)
    {
        builder.ToTable("BlockedTimeSlots", t =>
            t.HasCheckConstraint("CK_BlockedTimeSlots_TimeOrder", "\"EndUtc\" > \"StartUtc\""));

        builder.HasKey(x => x.Id);

        builder.Property(x => x.Reason).HasMaxLength(200);
        builder.Property(x => x.CreatedAtUtc).HasDefaultValueSql("now()");

        builder.HasOne<Provider>()
            .WithMany()
            .HasForeignKey(x => x.ProviderId)
            .OnDelete(DeleteBehavior.Cascade);

        builder.HasIndex(x => new { x.ProviderId, x.StartUtc })
            .HasDatabaseName("IX_BlockedTimeSlots_ProviderId_StartUtc");
    }
}
