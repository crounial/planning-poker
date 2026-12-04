using Microsoft.EntityFrameworkCore;
using PlanningPoker.Domain.Rooms;

namespace PlanningPoker.Infrastructure.Persistence;

/// <summary>EF Core model for rooms, participants, stories, and votes (SQL Server / Azure SQL).</summary>
public class PlanningPokerDbContext(DbContextOptions<PlanningPokerDbContext> options) : DbContext(options)
{
    public DbSet<Room> Rooms => Set<Room>();

    public DbSet<Participant> Participants => Set<Participant>();

    public DbSet<Story> Stories => Set<Story>();

    public DbSet<Vote> Votes => Set<Vote>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        ArgumentNullException.ThrowIfNull(modelBuilder);
        modelBuilder.ApplyConfigurationsFromAssembly(typeof(PlanningPokerDbContext).Assembly);
    }
}
