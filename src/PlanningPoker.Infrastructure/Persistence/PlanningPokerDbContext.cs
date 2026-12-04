using Microsoft.EntityFrameworkCore;
using PlanningPoker.Domain.Rooms;
using PlanningPoker.Domain.Users;

namespace PlanningPoker.Infrastructure.Persistence;

/// <summary>EF Core model for rooms, participants, stories, votes, and signed-in users (SQL Server / Azure SQL).</summary>
public class PlanningPokerDbContext(DbContextOptions<PlanningPokerDbContext> options) : DbContext(options)
{
    public DbSet<Room> Rooms => Set<Room>();

    public DbSet<Participant> Participants => Set<Participant>();

    public DbSet<FacilitatorChange> FacilitatorChanges => Set<FacilitatorChange>();

    public DbSet<Story> Stories => Set<Story>();

    public DbSet<StoryBody> StoryBodies => Set<StoryBody>();

    public DbSet<Vote> Votes => Set<Vote>();

    public DbSet<User> Users => Set<User>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        ArgumentNullException.ThrowIfNull(modelBuilder);
        modelBuilder.ApplyConfigurationsFromAssembly(typeof(PlanningPokerDbContext).Assembly);
    }
}
