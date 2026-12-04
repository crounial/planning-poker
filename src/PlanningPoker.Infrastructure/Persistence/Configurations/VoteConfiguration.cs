using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using PlanningPoker.Domain.Rooms;

namespace PlanningPoker.Infrastructure.Persistence.Configurations;

internal sealed class VoteConfiguration : IEntityTypeConfiguration<Vote>
{
    public void Configure(EntityTypeBuilder<Vote> builder)
    {
        builder.ToTable("Votes", table =>
        {
            table.HasCheckConstraint("CK_Votes_Round", "[Round] >= 1");
        });

        builder.HasKey(v => v.Id);
        builder.Property(v => v.Id).ValueGeneratedNever();

        builder.Property(v => v.CardLabel).HasMaxLength(32).IsRequired();
        builder.Property(v => v.NumericValue).HasPrecision(18, 4);

        // One card per participant per story per round.
        builder.HasIndex(v => new { v.StoryId, v.ParticipantId, v.Round }).IsUnique();
        builder.HasIndex(v => v.ParticipantId);

        builder.HasOne(v => v.Story)
            .WithMany(s => s.Votes)
            .HasForeignKey(v => v.StoryId)
            .OnDelete(DeleteBehavior.Cascade);

        // NoAction: SQL Server rejects a second cascade path (Room -> Participant -> Vote
        // and Room -> Story -> Vote). Deleting a room still removes its votes through Stories.
        builder.HasOne(v => v.Participant)
            .WithMany(p => p.Votes)
            .HasForeignKey(v => v.ParticipantId)
            .OnDelete(DeleteBehavior.NoAction);
    }
}
