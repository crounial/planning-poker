using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using PlanningPoker.Domain.Rooms;

namespace PlanningPoker.Infrastructure.Persistence.Configurations;

internal sealed class StoryBodyConfiguration : IEntityTypeConfiguration<StoryBody>
{
    public void Configure(EntityTypeBuilder<StoryBody> builder)
    {
        builder.ToTable("StoryBodies");
        builder.HasKey(b => b.StoryId);
        builder.Property(b => b.StoryId).ValueGeneratedNever();
        builder.Property(b => b.Html).HasColumnType("nvarchar(max)").IsRequired();
    }
}
