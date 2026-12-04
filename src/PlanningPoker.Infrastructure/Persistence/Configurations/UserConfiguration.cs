using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using PlanningPoker.Domain.Users;

namespace PlanningPoker.Infrastructure.Persistence.Configurations;

internal sealed class UserConfiguration : IEntityTypeConfiguration<User>
{
    public void Configure(EntityTypeBuilder<User> builder)
    {
        builder.ToTable("Users");

        builder.HasKey(u => u.Id);
        builder.Property(u => u.Id).ValueGeneratedNever();

        // People are keyed by GitHub's numeric id, never by login or email.
        builder.Property(u => u.GitHubUserId).IsRequired();
        builder.HasIndex(u => u.GitHubUserId).IsUnique();

        builder.Property(u => u.Login).HasMaxLength(39).IsRequired();
        builder.Property(u => u.Name).HasMaxLength(255);
        builder.Property(u => u.AvatarUrl).HasMaxLength(2048).IsRequired();
        builder.Property(u => u.OrgRole).HasConversion<string>().HasMaxLength(16).IsRequired();
        builder.Property(u => u.MembershipState).HasConversion<string>().HasMaxLength(16).IsRequired();

        builder.Ignore(u => u.DisplayName);
    }
}
