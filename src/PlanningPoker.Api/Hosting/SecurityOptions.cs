using System.Collections.ObjectModel;

namespace PlanningPoker.Api.Hosting;

/// <summary>
/// Production hardening switches, read from the <c>Security</c> configuration section (appsettings, app settings,
/// or environment variables such as <c>Security__RequireHttps</c>). Nothing here is a secret.
/// </summary>
internal sealed class SecurityOptions
{
    public const string SectionName = "Security";

    /// <summary>
    /// Redirect HTTP to HTTPS, send HSTS, and always mark the participant cookie <c>Secure</c>. The health
    /// endpoints are exempt from the redirect so platform probes keep working. Off by default (local dev is HTTP).
    /// </summary>
    public bool RequireHttps { get; set; }

    /// <summary>
    /// Add <c>require-trusted-types-for 'script'</c> to the page's Content-Security-Policy, so the browser refuses any
    /// string handed to an HTML or script sink (<c>innerHTML</c>, <c>eval</c>) that Angular's own sanitizer did not
    /// vouch for. The app and its description panel were checked under it (Playwright, <c>trusted-types.e2e.ts</c>).
    /// </summary>
    public bool RequireTrustedTypes { get; set; }

    /// <summary>The public HTTPS port used in redirects (443 behind a platform front end).</summary>
    public int HttpsPort { get; set; } = 443;

    /// <summary>
    /// Extra browser origins (<c>scheme://host[:port]</c>) allowed to open the real-time connection, besides the
    /// site's own origin. Empty is right for the deployed app (one origin). Local development behind the Angular dev
    /// server needs none either, because the dev server forwards the page's own host name.
    /// </summary>
    public Collection<string> AllowedOrigins { get; } = [];

    public ForwardedHeaderSettings ForwardedHeaders { get; } = new();

    public RateLimitSettings RateLimits { get; } = new();
}

/// <summary>Trust in a reverse proxy or platform front end that terminates TLS and sets <c>X-Forwarded-*</c>.</summary>
internal sealed class ForwardedHeaderSettings
{
    /// <summary>Honour <c>X-Forwarded-For</c> and <c>X-Forwarded-Proto</c> from trusted proxies.</summary>
    public bool Enabled { get; set; }

    /// <summary>
    /// Trust the headers from any sender. Only safe when the app can be reached solely through the front end
    /// (for example Azure App Service). Otherwise a caller could forge their client address.
    /// </summary>
    public bool AllowAnyProxy { get; set; }

    /// <summary>Addresses of trusted proxies. Setting any proxy or network replaces the loopback default.</summary>
    public Collection<string> KnownProxies { get; } = [];

    /// <summary>Trusted proxy networks in CIDR form, for example <c>10.0.0.0/8</c>.</summary>
    public Collection<string> KnownNetworks { get; } = [];

    /// <summary>How many proxies in a chain to unwrap.</summary>
    public int ForwardLimit { get; set; } = 1;
}

/// <summary>Per-client limits. Counters live in memory, which fits the single-instance deployment.</summary>
internal sealed class RateLimitSettings
{
    public bool Enabled { get; set; } = true;

    /// <summary>All <c>/api</c> calls except health, per client address, per minute.</summary>
    public int RequestsPerMinute { get; set; } = 600;

    /// <summary>Room creation, per client address, per minute.</summary>
    public int CreateRoomsPerMinute { get; set; } = 20;

    /// <summary>Wrong passphrases one client may try for one room inside the window.</summary>
    public int PassphraseFailuresPerClient { get; set; } = 5;

    /// <summary>Wrong passphrases all clients together may try for one room inside the window.</summary>
    public int PassphraseFailuresPerRoom { get; set; } = 100;

    /// <summary>Length of the passphrase window, in minutes. A lockout ends when the window does.</summary>
    public int PassphraseWindowMinutes { get; set; } = 15;

    /// <summary>
    /// GitHub issue fetches (adding a story from a link, Refresh, and the automatic refresh on select) one person may
    /// trigger per minute. They share the installation's rate limit with everybody else in the organization. A bulk
    /// paste of 50 links is 50 fetches, so the default leaves room for that plus a few refreshes.
    /// </summary>
    public int GitHubFetchesPerUserPerMinute { get; set; } = 60;

    /// <summary>
    /// The same fetches per person per hour. The organization shares one hourly GitHub budget for the app (at least 5,000 an
    /// hour on a standard installation), so a per-minute limit alone would let one person use most of it. A busy
    /// planning session (a bulk paste of 50, some refreshes) is far below this.
    /// </summary>
    public int GitHubFetchesPerUserPerHour { get; set; } = 600;

    /// <summary>
    /// Requests to the GitHub sign-in endpoints (<c>/api/auth/github/*</c>) per client address per minute. Each
    /// completed sign-in makes three calls to GitHub, so these get their own budget. The default of 120 is two
    /// requests (start and callback) for each of 60 sign-ins a minute: a whole team behind one office address can
    /// start a meeting together.
    /// </summary>
    public int SignInRequestsPerMinute { get; set; } = 120;
}
