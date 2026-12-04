using System.Net;
using System.Threading.RateLimiting;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.AspNetCore.HttpsPolicy;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.Extensions.Options;

namespace PlanningPoker.Api.Hosting;

/// <summary>Wires the <see cref="SecurityOptions"/> into forwarded headers, HTTPS, HSTS, and rate limiting.</summary>
internal static partial class HostingSetup
{
    public const string CreateRoomPolicy = "create-room";

    public static IServiceCollection AddPlanningPokerHardening(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);

        services.AddOptions<SecurityOptions>().BindConfiguration(SecurityOptions.SectionName);
        services.AddSingleton<PassphraseGuard>();

        services.AddOptions<ForwardedHeadersOptions>().Configure<IOptions<SecurityOptions>>((options, security) =>
        {
            var settings = security.Value.ForwardedHeaders;
            options.ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto;
            options.ForwardLimit = Math.Max(1, settings.ForwardLimit);

            if (settings.AllowAnyProxy)
            {
                options.KnownProxies.Clear();
                options.KnownIPNetworks.Clear();
            }
            else if (settings.KnownProxies.Count > 0 || settings.KnownNetworks.Count > 0)
            {
                options.KnownProxies.Clear();
                options.KnownIPNetworks.Clear();
                foreach (var proxy in settings.KnownProxies)
                {
                    options.KnownProxies.Add(IPAddress.Parse(proxy));
                }

                foreach (var network in settings.KnownNetworks)
                {
                    options.KnownIPNetworks.Add(System.Net.IPNetwork.Parse(network));
                }
            }
        });

        services.AddOptions<HttpsRedirectionOptions>().Configure<IOptions<SecurityOptions>>((options, security) =>
        {
            options.HttpsPort = security.Value.HttpsPort;
            options.RedirectStatusCode = StatusCodes.Status308PermanentRedirect;
        });

        services.AddHsts(options =>
        {
            options.MaxAge = TimeSpan.FromDays(180);
            options.IncludeSubDomains = false;
            options.Preload = false;
        });

        services.AddOptions<RateLimiterOptions>().Configure<IOptions<SecurityOptions>>((options, security) =>
        {
            var limits = security.Value.RateLimits;
            options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
            options.OnRejected = WriteRejectedAsync;

            options.GlobalLimiter = PartitionedRateLimiter.Create<HttpContext, string>(http =>
            {
                if (!limits.Enabled || !IsApiCall(http.Request.Path))
                {
                    return RateLimitPartition.GetNoLimiter("none");
                }

                // Sign-in calls GitHub, so it has its own, smaller bucket (they do not also use the general one).
                return IsSignInCall(http.Request.Path)
                    ? RateLimitPartition.GetFixedWindowLimiter(
                        "sign-in:" + ClientAddress.Of(http),
                        _ => Window(limits.SignInRequestsPerMinute))
                    : RateLimitPartition.GetFixedWindowLimiter(
                        ClientAddress.Of(http),
                        _ => Window(limits.RequestsPerMinute));
            });

            options.AddPolicy(CreateRoomPolicy, http =>
                limits.Enabled
                    ? RateLimitPartition.GetFixedWindowLimiter(
                        ClientAddress.Of(http),
                        _ => Window(limits.CreateRoomsPerMinute))
                    : RateLimitPartition.GetNoLimiter("none"));
        });
        services.AddRateLimiter(_ => { });

        return services;
    }

    private static bool IsSignInCall(PathString path) => path.StartsWithSegments("/api/auth/github");

    private static bool IsApiCall(PathString path) =>
        path.StartsWithSegments("/api") && !path.StartsWithSegments("/api/health");

    private static FixedWindowRateLimiterOptions Window(int perMinute) => new()
    {
        PermitLimit = Math.Max(1, perMinute),
        Window = TimeSpan.FromMinutes(1),
        QueueLimit = 0,
    };

    private static async ValueTask WriteRejectedAsync(OnRejectedContext context, CancellationToken _)
    {
        var http = context.HttpContext;
        var retryAfter = context.Lease.TryGetMetadata(MetadataName.RetryAfter, out var wait)
            ? (int)Math.Ceiling(wait.TotalSeconds)
            : 60;
        await WriteTooManyRequestsAsync(http, retryAfter);
    }

    /// <summary>A 429 problem response with <c>Retry-After</c>, shared by the limiter and the passphrase guard.</summary>
    public static async Task WriteTooManyRequestsAsync(HttpContext http, int retryAfterSeconds)
    {
        ArgumentNullException.ThrowIfNull(http);
        // Security event: who asked is not logged (an address is personal data); the route says what was limited.
        var route = (http.GetEndpoint() as RouteEndpoint)?.RoutePattern.RawText ?? (http.Request.Path.StartsWithSegments("/api/auth/github") ? "/api/auth/github" : "(no route)");
        LogRateLimited(http.RequestServices.GetRequiredService<ILoggerFactory>().CreateLogger("PlanningPoker.Security"), route);
        http.Response.StatusCode = StatusCodes.Status429TooManyRequests;
        http.Response.Headers.RetryAfter = Math.Max(1, retryAfterSeconds).ToString(System.Globalization.CultureInfo.InvariantCulture);
        http.Response.Headers.CacheControl = "no-store";
        await Results.Problem(
            title: "Too many requests",
            detail: $"Slow down and try again in {Math.Max(1, retryAfterSeconds)} seconds.",
            statusCode: StatusCodes.Status429TooManyRequests).ExecuteAsync(http);
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Rate limit reached on {Route}; answered 429")]
    private static partial void LogRateLimited(ILogger logger, string route);
}
