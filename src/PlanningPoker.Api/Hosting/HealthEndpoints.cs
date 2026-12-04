using Microsoft.Extensions.Diagnostics.HealthChecks;
using PlanningPoker.Infrastructure.Persistence;

namespace PlanningPoker.Api.Hosting;

internal static class HealthEndpoints
{
    public const string ReadyTag = "ready";

    public static IServiceCollection AddPlanningPokerHealthChecks(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);
        services.AddHealthChecks().AddCheck<DatabaseHealthCheck>("database", tags: [ReadyTag]);
        return services;
    }

    /// <summary>
    /// <c>/api/health</c> says the process is up (liveness; no database). <c>/api/health/ready</c> also needs the
    /// database. Neither names the failing part or leaks a connection detail.
    /// </summary>
    public static IEndpointRouteBuilder MapPlanningPokerHealth(this IEndpointRouteBuilder app)
    {
        ArgumentNullException.ThrowIfNull(app);

        var group = app.MapGroup("/api/health").WithTags("Health");
        group.AddEndpointFilter(async (context, next) =>
        {
            context.HttpContext.Response.Headers.CacheControl = "no-store";
            return await next(context);
        });

        group.MapGet("/", () => Results.Ok(new HealthBody("ok")))
            .WithName("Health")
            .WithSummary("Liveness: the process is running.");

        group.MapGet("/ready", async (HealthCheckService health, CancellationToken cancellationToken) =>
            {
                var report = await health.CheckHealthAsync(r => r.Tags.Contains(ReadyTag), cancellationToken);
                return report.Status == HealthStatus.Healthy
                    ? Results.Ok(new HealthBody("ok"))
                    : Results.Json(new HealthBody("unavailable"), statusCode: StatusCodes.Status503ServiceUnavailable);
            })
            .WithName("Ready")
            .WithSummary("Readiness: the process is running and the database answers.");

        return app;
    }

    private sealed record HealthBody(string Status);

    private sealed class DatabaseHealthCheck(PlanningPokerDbContext db) : IHealthCheck
    {
        public async Task<HealthCheckResult> CheckHealthAsync(
            HealthCheckContext context,
            CancellationToken cancellationToken = default)
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            timeout.CancelAfter(TimeSpan.FromSeconds(5));
            try
            {
                return await db.Database.CanConnectAsync(timeout.Token)
                    ? HealthCheckResult.Healthy()
                    : HealthCheckResult.Unhealthy("The database did not answer.");
            }
            catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
            {
                return HealthCheckResult.Unhealthy("The database did not answer in time.");
            }
        }
    }
}
