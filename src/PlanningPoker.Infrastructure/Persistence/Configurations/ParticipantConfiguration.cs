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

        builder.HasIndex(p => p.RoomId);
    }
}
