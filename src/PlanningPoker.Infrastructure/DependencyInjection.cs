using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using PlanningPoker.Infrastructure.Persistence;

namespace PlanningPoker.Infrastructure;

public static class DependencyInjection
{
    /// <summary>Name of the connection string read from configuration (user secrets, environment, or Key Vault).</summary>
    public const string ConnectionStringName = "PlanningPoker";

    /// <summary>
    /// Registers <see cref="PlanningPokerDbContext"/>. The connection string is read the first time the
    /// context is created, so hosts that never touch the database (such as the health check) start without one.
    /// </summary>
    public static IServiceCollection AddPlanningPokerInfrastructure(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);

        services.AddDbContext<PlanningPokerDbContext>((serviceProvider, options) =>
        {
            var configuration = serviceProvider.GetRequiredService<IConfiguration>();
            var connectionString = configuration.GetConnectionString(ConnectionStringName);

            if (string.IsNullOrWhiteSpace(connectionString))
            {
                throw new InvalidOperationException(
                    $"Connection string '{ConnectionStringName}' is not configured. " +
                    "Set it with 'dotnet user-secrets' or the ConnectionStrings__PlanningPoker environment variable.");
            }

            options.UseSqlServer(connectionString);
        });

        return services;
    }
}
