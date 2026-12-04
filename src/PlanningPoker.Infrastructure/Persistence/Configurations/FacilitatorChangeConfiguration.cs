using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using PlanningPoker.Domain.Rooms;

namespace PlanningPoker.Infrastructure.Persistence.Configurations;

internal sealed class FacilitatorChangeConfiguration : IEntityTypeConfiguration<FacilitatorChange>
{
    public void Configure(EntityTypeBuilder<FacilitatorChange> builder)
    {
        builder.ToTable("FacilitatorChanges");

        builder.HasKey(c => c.Id);
        builder.Property(c => c.Id).ValueGeneratedNever();
        builder.Property(c => c.Kind).HasConversion<string>().HasMaxLength(16).IsRequired();

        builder.HasOne(c => c.Room)
            .WithMany()
            .HasForeignKey(c => c.RoomId)
            .OnDelete(DeleteBehavior.Cascade);

        // The log is read newest first for one room.
        builder.HasIndex(c => new { c.RoomId, c.At });
    }
}
