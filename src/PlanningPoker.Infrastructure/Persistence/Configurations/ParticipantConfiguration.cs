using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using PlanningPoker.Domain.Rooms;

namespace PlanningPoker.Infrastructure.Persistence.Configurations;

internal sealed class ParticipantConfiguration : IEntityTypeConfiguration<Participant>
{
    public void Configure(EntityTypeBuilder<Participant> builder)
    {
        builder.ToTable("Participants");

        builder.HasKey(p => p.Id);
        builder.Property(p => p.Id).ValueGeneratedNever();

        builder.Property(p => p.DisplayName).HasMaxLength(50).IsRequired();
        builder.Property(p => p.Role).HasConversion<string>().HasMaxLength(16).IsRequired();

        // A person is in a room at most once. Rooms from before sign-in have no user and are not constrained.
        builder.HasOne(p => p.User)
            .WithMany()
            .HasForeignKey(p => p.UserId)
            .OnDelete(DeleteBehavior.Restrict);
        builder.HasIndex(p => new { p.RoomId, p.UserId })
            .IsUnique()
            .HasDatabaseName("IX_Participants_RoomId_UserId")
            .HasFilter("[UserId] IS NOT NULL");

        // A room has at most one facilitator, whatever races. Changing hands is demote-then-promote (two saves in
        // one transaction), so this index is what makes a second concurrent promotion fail instead of corrupt.
        builder.HasIndex(p => p.RoomId)
            .IsUnique()
            .HasDatabaseName(UniqueViolations.FacilitatorIndex)
            .HasFilter("[Role] = N'Facilitator'");

        // Display names are not unique: two people can both be called Alex (the login tells them apart).
        // This index serves lookups by RoomId.
        builder.HasIndex(p => new { p.RoomId, p.DisplayName });
    }
}
