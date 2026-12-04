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

        builder.Property(p => p.TokenHash)
            .HasMaxLength(ParticipantToken.HashLength)
            .IsFixedLength()
            .IsUnicode(false)
            .IsRequired();
        builder.HasIndex(p => p.TokenHash).IsUnique();

        // Display names are unique within a room. The comparison uses the database collation, which is
        // case-insensitive by default on SQL Server and Azure SQL (SQL_Latin1_General_CP1_CI_AS).
        // This index also serves lookups by RoomId.
        builder.HasIndex(p => new { p.RoomId, p.DisplayName }).IsUnique();
    }
}
