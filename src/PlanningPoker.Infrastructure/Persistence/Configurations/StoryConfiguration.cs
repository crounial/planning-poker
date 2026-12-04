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
        builder.Property(s => s.ExternalUrl).HasMaxLength(2048);
        builder.Property(s => s.Status).HasConversion<string>().HasMaxLength(16).IsRequired();
        builder.Property(s => s.FinalEstimate).HasMaxLength(32);

        builder.Property(s => s.Source).HasConversion<string>().HasMaxLength(16).HasDefaultValue(StorySource.Manual).IsRequired();
        builder.Property(s => s.GitHubOwner).HasMaxLength(39);
        builder.Property(s => s.GitHubRepo).HasMaxLength(100);
        builder.Property(s => s.IssueKind).HasConversion<string>().HasMaxLength(16);
        builder.Property(s => s.IssueState).HasConversion<string>().HasMaxLength(16);
        builder.Property(s => s.ExternalKey).HasMaxLength(200);
        builder.Property(s => s.IssueEtag).HasMaxLength(200);
        builder.Property(s => s.FetchStatus).HasConversion<string>().HasMaxLength(16);

        builder.HasIndex(s => new { s.RoomId, s.SortOrder });

        builder.HasOne(s => s.Body)
            .WithOne(b => b.Story)
            .HasForeignKey<StoryBody>(b => b.StoryId)
            .OnDelete(DeleteBehavior.Cascade);

        // One story per GitHub issue in a room. The check before the fetch is by name; this is the final guard.
        builder.HasIndex(s => new { s.RoomId, s.GitHubIssueId })
            .IsUnique()
            .HasFilter("[GitHubIssueId] IS NOT NULL")
            .HasDatabaseName("IX_Stories_RoomId_GitHubIssueId");
    }
}
