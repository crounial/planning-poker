using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Authentication.OAuth;
using Microsoft.Extensions.Options;
using PlanningPoker.Api.Hosting;

namespace PlanningPoker.Api.Auth;

/// <summary>Registers the GitHub sign-in: session cookie, built-in OAuth handler, GitHub client, token provider, re-check.</summary>
internal static class AuthSetup
{
    /// <summary>The cookie scheme that holds the signed-in person (not the default scheme: rooms still use participant tokens).</summary>
    public const string SessionScheme = "GitHubSession";

    public const string GitHubScheme = "GitHub";

    public const string SessionCookieName = "pp_session";

    public const string CallbackPath = "/api/auth/github/callback";

    public const string CsrfCookieName = "XSRF-TOKEN";

    public const string CsrfHeaderName = "X-XSRF-TOKEN";

    public static IServiceCollection AddPlanningPokerGitHubServices(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);

        services.AddOptions<GitHubOptions>().BindConfiguration(GitHubOptions.SectionName);

        // Never follows redirects: a 302 from the membership endpoint means "cannot tell", not "go there".
        services.AddHttpClient(GitHubApiClient.HttpClientName, (provider, client) =>
        {
            var settings = provider.GetRequiredService<IOptions<GitHubOptions>>().Value;
            client.BaseAddress = new Uri(settings.ApiBaseUrl.AbsoluteUri.TrimEnd('/') + "/");
            client.Timeout = TimeSpan.FromSeconds(15);
        })
        .ConfigurePrimaryHttpMessageHandler(() => new SocketsHttpHandler
        {
            AllowAutoRedirect = false,
            PooledConnectionLifetime = TimeSpan.FromMinutes(5),
        });

        services.AddSingleton<GitHubApiClient>();
        services.AddSingleton<InstallationTokenProvider>();
        services.AddScoped<GitHubSignInService>();
        services.AddScoped<SessionService>();
        services.AddScoped<MembershipChecker>();
        services.AddHostedService<MembershipRecheckService>();

        services.AddSingleton<IConfigureOptions<OAuthOptions>, ConfigureGitHubOAuth>();
        services.AddSingleton<IConfigureOptions<CookieAuthenticationOptions>, ConfigureSessionCookie>();
        services.AddSingleton<IConfigureOptions<AntiforgeryOptions>, ConfigureAntiforgery>();
        services.AddAntiforgery();

        return services;
    }

    public static AuthenticationBuilder AddPlanningPokerGitHub(this AuthenticationBuilder builder)
    {
        ArgumentNullException.ThrowIfNull(builder);

        // Every option value is filled in by the Configure* classes below, from configuration at first use, so the
        // app starts (and rooms keep working) when GitHub is not configured. The scheme answers nothing useful
        // then: the login endpoint says "not configured".
        return builder
            .AddCookie(SessionScheme, _ => { })
            .AddOAuth(GitHubScheme, _ => { });
    }

    private static bool SecureCookies(IOptions<SecurityOptions> security) => security.Value.RequireHttps;

    private sealed class ConfigureGitHubOAuth(IOptions<GitHubOptions> github, IOptions<SecurityOptions> security)
        : IConfigureNamedOptions<OAuthOptions>
    {
        public void Configure(OAuthOptions options) => Configure(GitHubScheme, options);

        public void Configure(string? name, OAuthOptions options)
        {
            ArgumentNullException.ThrowIfNull(options);
            if (name != GitHubScheme)
            {
                return;
            }

            var settings = github.Value;
            // Placeholders keep the options valid when GitHub is not configured; they are never sent anywhere
            // because the login endpoint refuses to start a sign-in in that case.
            options.ClientId = string.IsNullOrWhiteSpace(settings.ClientId) ? "not-configured" : settings.ClientId;
            options.ClientSecret = string.IsNullOrWhiteSpace(settings.ClientSecret) ? "not-configured" : settings.ClientSecret;
            options.AuthorizationEndpoint = settings.AuthorizeEndpoint.AbsoluteUri;
            options.TokenEndpoint = settings.TokenEndpoint.AbsoluteUri;
            options.UserInformationEndpoint = new Uri(settings.ApiBaseUrl, "user").AbsoluteUri;
            options.CallbackPath = CallbackPath;
            options.SignInScheme = SessionScheme;

            // PKCE is "strongly recommended" by GitHub (S256 only); ASP.NET Core defaults it to off.
            options.UsePkce = true;

            // The user's token is used once inside the callback and then discarded.
            options.SaveTokens = false;
            options.BackchannelTimeout = TimeSpan.FromSeconds(15);
            options.Events = new GitHubOAuthEvents();

            // The default (SameSite=None) is dropped by browsers over plain HTTP. The callback is a top-level GET
            // navigation from github.com, which Lax cookies accompany.
            options.CorrelationCookie.Name = "pp_oauth_correlation";
            options.CorrelationCookie.SameSite = SameSiteMode.Lax;
            options.CorrelationCookie.SecurePolicy = SecureCookies(security) ? CookieSecurePolicy.Always : CookieSecurePolicy.SameAsRequest;
        }
    }

    private sealed class ConfigureSessionCookie(IOptions<GitHubOptions> github, IOptions<SecurityOptions> security)
        : IConfigureNamedOptions<CookieAuthenticationOptions>
    {
        public void Configure(CookieAuthenticationOptions options) => Configure(SessionScheme, options);

        public void Configure(string? name, CookieAuthenticationOptions options)
        {
            ArgumentNullException.ThrowIfNull(options);
            if (name != SessionScheme)
            {
                return;
            }

            options.Cookie.Name = SessionCookieName;
            options.Cookie.HttpOnly = true;
            options.Cookie.SameSite = SameSiteMode.Lax;
            options.Cookie.SecurePolicy = SecureCookies(security) ? CookieSecurePolicy.Always : CookieSecurePolicy.SameAsRequest;
            options.Cookie.IsEssential = true;

            // Absolute: the session never slides.
            options.ExpireTimeSpan = github.Value.SessionLifetime;
            options.SlidingExpiration = false;

            // An API answers with a status, never a redirect to a login page.
            options.Events.OnRedirectToLogin = context =>
            {
                context.Response.StatusCode = StatusCodes.Status401Unauthorized;
                return Task.CompletedTask;
            };
            options.Events.OnRedirectToAccessDenied = context =>
            {
                context.Response.StatusCode = StatusCodes.Status403Forbidden;
                return Task.CompletedTask;
            };
        }
    }

    private sealed class ConfigureAntiforgery(IOptions<SecurityOptions> security) : IConfigureOptions<AntiforgeryOptions>
    {
        public void Configure(AntiforgeryOptions options)
        {
            ArgumentNullException.ThrowIfNull(options);
            options.HeaderName = CsrfHeaderName;
            options.Cookie.Name = "pp_antiforgery";
            options.Cookie.HttpOnly = true;
            options.Cookie.SameSite = SameSiteMode.Strict;
            options.Cookie.SecurePolicy = SecureCookies(security) ? CookieSecurePolicy.Always : CookieSecurePolicy.SameAsRequest;
        }
    }
}
