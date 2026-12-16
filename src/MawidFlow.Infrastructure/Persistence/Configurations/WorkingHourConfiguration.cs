using MawidFlow.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace MawidFlow.Infrastructure.Persistence.Configurations;

public sealed class WorkingHourConfiguration : IEntityTypeConfiguration<WorkingHour>
{
    public void Configure(EntityTypeBuilder<WorkingHour> builder)
    {
        builder.ToTable("WorkingHours", t =>
        {
            t.HasCheckConstraint("CK_WorkingHours_DayOfWeek", "\"DayOfWeek\" BETWEEN 0 AND 6");
            t.HasCheckConstraint("CK_WorkingHours_TimeOrder", "\"EndTime\" > \"StartTime\"");
        });

        builder.HasKey(x => x.Id);

        builder.Property(x => x.StartTime).HasColumnType("time(0)");
        builder.Property(x => x.EndTime).HasColumnType("time(0)");

        builder.HasOne<Provider>()
            .WithMany()
            .HasForeignKey(x => x.ProviderId)
            .OnDelete(DeleteBehavior.Cascade);

        builder.HasIndex(x => new { x.ProviderId, x.DayOfWeek, x.StartTime })
            .IsUnique()
            .HasDatabaseName("UX_WorkingHours_Provider_Day_Start");
    }
}
