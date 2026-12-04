using System.Diagnostics;
using Microsoft.Extensions.Options;
using PlanningPoker.Api.Auth;

namespace PlanningPoker.Api.Hosting;

internal static partial class PipelineExtensions
{
    /// <summary>
    /// Script and style come only from this origin. Angular's own styles are inline, hence <c>style-src</c>
    /// allows <c>'unsafe-inline'</c> for styles (never for scripts). The theme bootstrap is a same-origin file.
    /// </summary>
    internal const string AppContentSecurityPolicy =
        "default-src 'self'; script-src 'self'; style-src 'self' 'unsafe-inline'; img-src 'self' data: https://avatars.githubusercontent.com; "
        + "font-src 'self'; connect-src 'self'; object-src 'none'; base-uri 'self'; form-action 'self'; "
        + "frame-ancestors 'none'";

    /// <summary>Appended to the page policy when <c>Security:RequireTrustedTypes</c> is on.</summary>
    internal const string TrustedTypesDirective = "; require-trusted-types-for 'script'";

    internal const string ApiContentSecurityPolicy = "default-src 'none'; frame-ancestors 'none'";

    /// <summary>Honour <c>X-Forwarded-For</c> / <c>-Proto</c> from trusted proxies, when switched on.</summary>
    public static WebApplication UsePlanningPokerForwardedHeaders(this WebApplication app)
    {
        ArgumentNullException.ThrowIfNull(app);
        var security = app.Services.GetRequiredService<IOptions<SecurityOptions>>().Value;
        if (security.ForwardedHeaders.Enabled)
        {
            app.UseForwardedHeaders();
        }

        return app;
    }

    /// <summary>Redirect to HTTPS and send HSTS when <c>Security:RequireHttps</c> is on. Health stays on HTTP.</summary>
    public static WebApplication UsePlanningPokerHttps(this WebApplication app)
    {
        ArgumentNullException.ThrowIfNull(app);
        var security = app.Services.GetRequiredService<IOptions<SecurityOptions>>().Value;
        if (security.RequireHttps)
        {
            app.UseWhen(
                http => !http.Request.Path.StartsWithSegments("/api/health"),
                branch =>
                {
                    branch.UseHsts();
                    branch.UseHttpsRedirection();
                });
        }

        return app;
    }

    /// <summary>Response headers that harden every reply; the policy is stricter for API paths.</summary>
    public static WebApplication UseSecurityHeaders(this WebApplication app)
    {
        ArgumentNullException.ThrowIfNull(app);
        var pagePolicy = app.Services.GetRequiredService<IOptions<SecurityOptions>>().Value.RequireTrustedTypes
            ? AppContentSecurityPolicy + TrustedTypesDirective
            : AppContentSecurityPolicy;
        app.Use(async (http, next) =>
        {
            var headers = http.Response.Headers;
            headers.XContentTypeOptions = "nosniff";
            headers.XFrameOptions = "DENY";
            headers["Referrer-Policy"] = "no-referrer";
            headers["Permissions-Policy"] = "camera=(), microphone=(), geolocation=(), payment=()";
            headers.ContentSecurityPolicy = http.Request.Path.StartsWithSegments("/api")
                ? ApiContentSecurityPolicy
                : pagePolicy;
            await next(http);
        });
        return app;
    }

    /// <summary>
    /// Browsers do not apply CORS to WebSockets, so a page on another origin could try to open the real-time
    /// connection with the person's cookie (the cookie is SameSite=Lax, which already stops other sites; this also
    /// stops a sibling host name). A hub request that carries an <c>Origin</c> header is refused unless it is this
    /// site's own origin or one listed in <c>Security:AllowedOrigins</c>. Requests without the header (tools, tests)
    /// are not browsers and are left to the session check.
    /// </summary>
    public static WebApplication UseHubOriginCheck(this WebApplication app)
    {
        ArgumentNullException.ThrowIfNull(app);
        var extra = app.Services.GetRequiredService<IOptions<SecurityOptions>>().Value.AllowedOrigins
            .Select(NormalizeOrigin)
            .Where(origin => origin is not null)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        var logger = app.Services.GetRequiredService<ILoggerFactory>().CreateLogger("PlanningPoker.Security");
        app.Use(async (http, next) =>
        {
            if (http.Request.Path.StartsWithSegments(Realtime.RoomMemberAuthentication.HubPath, StringComparison.OrdinalIgnoreCase)
                && http.Request.Headers.TryGetValue("Origin", out var values)
                && values.Count > 0)
            {
                var origin = NormalizeOrigin(values.ToString());
                var own = NormalizeOrigin($"{http.Request.Scheme}://{http.Request.Host}");
                if (origin is null
                    || !string.Equals(origin, own, StringComparison.OrdinalIgnoreCase) && !extra.Contains(origin))
                {
                    LogOriginRefused(logger);
                    http.Response.StatusCode = StatusCodes.Status403Forbidden;
                    http.Response.Headers.CacheControl = "no-store";
                    return;
                }
            }

            await next(http);
        });
        return app;
    }

    /// <summary><c>scheme://host[:port]</c> in lower case, or null when the text is not an http(s) origin.</summary>
    internal static string? NormalizeOrigin(string? text) =>
        Uri.TryCreate(text, UriKind.Absolute, out var uri)
        && uri.Scheme is "http" or "https"
        && string.IsNullOrEmpty(uri.UserInfo)
        && uri.AbsolutePath == "/"
        && string.IsNullOrEmpty(uri.Query)
        && string.IsNullOrEmpty(uri.Fragment)
            ? uri.GetLeftPart(UriPartial.Authority).ToLowerInvariant()
            : null;

    /// <summary>
    /// One structured line per API call: method, route template, status, and time. Never the query string,
    /// headers, cookies, or bodies, so a participant token cannot reach the log.
    /// </summary>
    public static WebApplication UseRequestLogging(this WebApplication app)
    {
        ArgumentNullException.ThrowIfNull(app);
        var logger = app.Services.GetRequiredService<ILoggerFactory>().CreateLogger("PlanningPoker.Requests");
        app.Use(async (http, next) =>
        {
            var started = Stopwatch.GetTimestamp();
            try
            {
                await next(http);
            }
            finally
            {
                var path = http.Request.Path;
                if (path.StartsWithSegments("/api") || path.StartsWithSegments("/hubs"))
                {
                    var health = path.StartsWithSegments("/api/health");
                    if (logger.IsEnabled(health ? LogLevel.Debug : LogLevel.Information))
                    {
                        var route = (http.GetEndpoint() as RouteEndpoint)?.RoutePattern.RawText ?? "(no route)";
                        var elapsed = Stopwatch.GetElapsedTime(started).TotalMilliseconds;
                        if (health)
                        {
                            LogHealth(logger, http.Request.Method, route, http.Response.StatusCode, elapsed);
                        }
                        else
                        {
                            LogRequest(logger, http.Request.Method, route, http.Response.StatusCode, elapsed);
                        }
                    }
                }
            }
        });
        return app;
    }

    /// <summary>
    /// Serves the built Angular app from <c>wwwroot</c> when it contains an <c>index.html</c> (a published
    /// build). Unknown non-API paths fall back to <c>index.html</c> so deep links like <c>/r/ABC234</c> work.
    /// </summary>
    public static WebApplication UseAngularApp(this WebApplication app)
    {
        ArgumentNullException.ThrowIfNull(app);
        var files = app.Environment.WebRootFileProvider;
        var index = files.GetFileInfo("index.html");
        if (!index.Exists)
        {
            return app;
        }

        app.UseStaticFiles(new StaticFileOptions
        {
            OnPrepareResponse = context =>
            {
                var name = context.File.Name;
                context.Context.Response.Headers.CacheControl = name.Equals("index.html", StringComparison.OrdinalIgnoreCase)
                    ? "no-cache"
                    : name.EndsWith(".js", StringComparison.OrdinalIgnoreCase) || name.EndsWith(".css", StringComparison.OrdinalIgnoreCase)
                        && name.Contains('-', StringComparison.Ordinal)
                        ? "public, max-age=31536000, immutable"
                        : "public, max-age=3600";
            },
        });

        app.MapFallback(http =>
        {
            var path = http.Request.Path;
            if (!HttpMethods.IsGet(http.Request.Method)
                || path.StartsWithSegments("/api")
                || path.StartsWithSegments("/hubs")
                || path.StartsWithSegments("/openapi")
                || Path.HasExtension(path.Value))
            {
                http.Response.StatusCode = StatusCodes.Status404NotFound;
                return Task.CompletedTask;
            }

            http.Response.Headers.CacheControl = "no-cache";
            http.Response.ContentType = "text/html; charset=utf-8";
            return http.Response.SendFileAsync(files.GetFileInfo("index.html"));
        });
        return app;
    }

    /// <summary>Logs a warning for production settings that would make the site unreachable or unsafe.</summary>
    public static WebApplication CheckProductionSettings(this WebApplication app)
    {
        ArgumentNullException.ThrowIfNull(app);
        if (app.Environment.IsDevelopment())
        {
            return app;
        }

        var github = app.Services.GetRequiredService<IOptions<GitHubOptions>>().Value;
        var githubProblems = github.Problems(production: true);
        if (githubProblems.Count > 0)
        {
            // Refuse to start rather than run with a missing or half-resolved sign-in setup. The text names the
            // setting, never its value.
            throw new InvalidOperationException("GitHub settings are not usable: " + string.Join(" ", githubProblems));
        }

        var logger = app.Services.GetRequiredService<ILoggerFactory>().CreateLogger("PlanningPoker.Startup");
        if (github.AllowCustomEndpoints)
        {
            LogCustomEndpoints(logger);
        }

        var security = app.Services.GetRequiredService<IOptions<SecurityOptions>>().Value;
        var hosts = app.Configuration["AllowedHosts"];
        if (string.IsNullOrWhiteSpace(hosts) || hosts == "localhost")
        {
            LogAllowedHosts(logger);
        }

        if (!security.RequireHttps)
        {
            LogHttpsOff(logger);
        }

        if (security.RequireHttps && !security.ForwardedHeaders.Enabled)
        {
            LogForwardedOff(logger);
        }

        if (security.ForwardedHeaders.AllowAnyProxy)
        {
            LogAnyProxy(logger);
        }

        return app;
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "GitHub:AllowCustomEndpoints is on outside Development. The app's client secret and tokens go to whatever GitHub endpoints are configured. This is for tests only; remove the setting.")]
    private static partial void LogCustomEndpoints(ILogger logger);

    [LoggerMessage(Level = LogLevel.Warning, Message = "A real-time connection from another origin was refused")]
    private static partial void LogOriginRefused(ILogger logger);

    [LoggerMessage(Level = LogLevel.Information, Message = "{Method} {Route} answered {Status} in {ElapsedMs:0.0} ms")]
    private static partial void LogRequest(ILogger logger, string method, string route, int status, double elapsedMs);

    [LoggerMessage(Level = LogLevel.Debug, Message = "{Method} {Route} answered {Status} in {ElapsedMs:0.0} ms")]
    private static partial void LogHealth(ILogger logger, string method, string route, int status, double elapsedMs);

    [LoggerMessage(Level = LogLevel.Warning, Message = "AllowedHosts is 'localhost' or empty. Set AllowedHosts to this site's host name, or every request will be refused.")]
    private static partial void LogAllowedHosts(ILogger logger);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Security:RequireHttps is off outside Development. Cookies are not forced to Secure and HTTP is not redirected.")]
    private static partial void LogHttpsOff(ILogger logger);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Security:RequireHttps is on but forwarded headers are off. Behind a TLS-terminating proxy this causes redirect loops; enable Security:ForwardedHeaders.")]
    private static partial void LogForwardedOff(ILogger logger);

    [LoggerMessage(Level = LogLevel.Information, Message = "Forwarded headers are trusted from any sender (Security:ForwardedHeaders:AllowAnyProxy). Keep the app reachable only through the front end.")]
    private static partial void LogAnyProxy(ILogger logger);
}
