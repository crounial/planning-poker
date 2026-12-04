using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using PlanningPoker.Domain.Rooms;

namespace PlanningPoker.Infrastructure.Persistence.Configurations;

internal sealed class StoryConfiguration : IEntityTypeConfiguration<Story>
{
    public void Configure(EntityTypeBuilder<Story> builder)
    {
        builder.ToTable("Stories", table =>
        {
            table.HasCheckConstraint("CK_Stories_CurrentRound", "[CurrentRound] >= 1");
        });

        builder.HasKey(s => s.Id);
        builder.Property(s => s.Id).ValueGeneratedNever();

        builder.Property(s => s.Title).HasMaxLength(200).IsRequired();
        builder.Property(s => s.Description).HasMaxLength(4000);
        builder.Property(s => s.ExternalKey).HasMaxLength(100);
        builder.Property(s => s.ExternalUrl).HasMaxLength(2048);
        builder.Property(s => s.Status).HasConversion<string>().HasMaxLength(16).IsRequired();
        builder.Property(s => s.FinalEstimate).HasMaxLength(32);

        builder.HasIndex(s => new { s.RoomId, s.SortOrder });
    }
}
