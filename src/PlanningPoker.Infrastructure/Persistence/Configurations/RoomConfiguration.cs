using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using PlanningPoker.Domain.Rooms;

namespace PlanningPoker.Infrastructure.Persistence.Configurations;

internal sealed class RoomConfiguration : IEntityTypeConfiguration<Room>
{
    public void Configure(EntityTypeBuilder<Room> builder)
    {
        builder.ToTable("Rooms", table =>
        {
            table.HasCheckConstraint("CK_Rooms_TimerSecondsDefault", "[TimerSecondsDefault] >= 0");
            table.HasCheckConstraint("CK_Rooms_TimerDurationSeconds", "[TimerDurationSeconds] >= 0");
            table.HasCheckConstraint(
                "CK_Rooms_TimerRemainingSeconds",
                "[TimerRemainingSeconds] IS NULL OR [TimerRemainingSeconds] >= 0");
            table.HasCheckConstraint(
                "CK_Rooms_TimerStatus",
                "[TimerStatus] IN (N'Idle', N'Running', N'Paused', N'Expired')");
            table.HasCheckConstraint(
                "CK_Rooms_CustomDeckJson_IsJson",
                "[CustomDeckJson] IS NULL OR ISJSON([CustomDeckJson]) = 1");
        });

        builder.HasKey(r => r.Id);
        builder.Property(r => r.Id).ValueGeneratedNever();

        builder.Property(r => r.Code).HasMaxLength(16).IsRequired();
        builder.HasIndex(r => r.Code).IsUnique();

        builder.Property(r => r.Name).HasMaxLength(100).IsRequired();
        builder.Property(r => r.PassphraseHash).HasMaxLength(256);
        // owner/repo: an owner is at most 39 characters and a repository at most 100.
        builder.Property(r => r.DefaultGitHubRepository).HasMaxLength(140);
        builder.Property(r => r.DeckKind).HasConversion<string>().HasMaxLength(16).IsRequired();

        // Plain nvarchar(max) holding JSON; the check constraint above keeps it valid.
        builder.Property(r => r.CustomDeckJson).HasColumnType("nvarchar(max)");

        builder.Property(r => r.Status).HasConversion<string>().HasMaxLength(16).IsRequired();
        builder.Property(r => r.TimerStatus).HasConversion<string>().HasMaxLength(16).IsRequired();
        // Speeds the expiry worker: only running countdowns need their end time scanned.
        builder.HasIndex(r => r.TimerEndsAt)
            .HasDatabaseName("IX_Rooms_RunningTimerEndsAt")
            .HasFilter("[TimerStatus] = N'Running'");

        // Who made the room: informational, never authority. Null for rooms from before sign-in.
        builder.HasOne<PlanningPoker.Domain.Users.User>()
            .WithMany()
            .HasForeignKey(r => r.CreatedByUserId)
            .OnDelete(DeleteBehavior.Restrict);

        // Nullable until the first join completes. NoAction avoids a delete cycle with Participants.
        builder.HasOne<Participant>()
            .WithMany()
            .HasForeignKey(r => r.FacilitatorParticipantId)
            .OnDelete(DeleteBehavior.NoAction);
        builder.HasIndex(r => r.FacilitatorParticipantId);

        // NoAction avoids a delete cycle with Stories (the room also cascades to its stories).
        builder.HasOne(r => r.CurrentStory)
            .WithMany()
            .HasForeignKey(r => r.CurrentStoryId)
            .OnDelete(DeleteBehavior.NoAction);
        builder.HasIndex(r => r.CurrentStoryId);

        builder.HasMany(r => r.Participants)
            .WithOne(p => p.Room)
            .HasForeignKey(p => p.RoomId)
            .OnDelete(DeleteBehavior.Cascade);

        builder.HasMany(r => r.Stories)
            .WithOne(s => s.Room)
            .HasForeignKey(s => s.RoomId)
            .OnDelete(DeleteBehavior.Cascade);
    }
}
