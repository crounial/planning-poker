using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.Authentication;
using Microsoft.Extensions.Options;
using PlanningPoker.Api.Hosting;

namespace PlanningPoker.Api.Auth;

internal sealed record AccountResponse(Guid Id, string Login, string? Name, string DisplayName, string AvatarUrl);

/// <summary>
/// What the browser needs to know about sign-in. <c>Enabled</c> is false when GitHub is not configured (rooms keep
/// working the old way). <c>SessionEnded</c> says a session existed but can no longer be confirmed.
/// </summary>
internal sealed record MeResponse(bool Enabled, string? Organization, bool SignedIn, bool SessionEnded, AccountResponse? Account);

internal static class AuthEndpoints
{
    public const string RevokedProblemType = "urn:planning-poker:not-an-org-member";

    public static IEndpointRouteBuilder MapAuthEndpoints(this IEndpointRouteBuilder app)
    {
        ArgumentNullException.ThrowIfNull(app);

        var group = app.MapGroup("/api/auth").WithTags("Auth");
        group.AddEndpointFilter(async (context, next) =>
        {
            context.HttpContext.Response.Headers.CacheControl = "no-store";
            return await next(context);
        });

        group.MapGet("/github/login", LoginAsync)
            .WithName("GitHubLogin")
            .WithSummary("Start signing in with GitHub.")
            .WithDescription(
                "Redirects to GitHub. After the member check the browser returns to 'returnUrl' (a path on this site). "
                + "'select=1' asks GitHub to show its account picker. "
                + "The callback is /api/auth/github/callback, handled by the OAuth handler.");

        group.MapGet("/me", GetMeAsync)
            .WithName("GetMe")
            .WithSummary("Who is signed in, and whether GitHub sign-in is switched on.")
            .WithDescription(
                "Always 200 when there is no session. 403 (problem type not-an-org-member) once when the person was removed from the organization; the session cookie is cleared by that answer.");

        group.MapPost("/logout", LogoutAsync)
            .AddEndpointFilter<AntiforgeryFilter>()
            .WithName("Logout")
            .WithSummary("End the session. Needs the X-XSRF-TOKEN header.");

        // The page for refused sign-ins. It answers 403 with the Angular shell (or a plain page when the app is not
        // served from here, as in development, where the Angular dev server serves this route itself).
        app.MapGet("/access-denied", AccessDeniedPageAsync).ExcludeFromDescription();

        return app;
    }

    private static IResult LoginAsync(string? returnUrl, string? select, IOptions<GitHubOptions> github)
    {
        if (!github.Value.IsConfigured)
        {
            return Results.Problem(
                title: "GitHub sign-in is not configured",
                detail: "Set GitHub:Organization, GitHub:ClientId and GitHub:ClientSecret (see the README).",
                statusCode: StatusCodes.Status503ServiceUnavailable);
        }

        var properties = new AuthenticationProperties { RedirectUri = ReturnUrl.Sanitize(returnUrl) };
        if (select == "1")
        {
            // "Sign in with a different account": ask GitHub to show its account picker.
            properties.Items[GitHubOAuthEvents.SelectAccountItem] = "1";
        }

        return Results.Challenge(properties, [AuthSetup.GitHubScheme]);
    }

    private static async Task<IResult> GetMeAsync(
        HttpContext http,
        SessionService sessions,
        IAntiforgery antiforgery,
        IOptions<GitHubOptions> github,
        IOptions<SecurityOptions> security,
        CancellationToken cancellationToken)
    {
        // The double-submit token for the POSTs that follow: a readable cookie Angular copies into a header.
        var tokens = antiforgery.GetAndStoreTokens(http);
        http.Response.Cookies.Append(AuthSetup.CsrfCookieName, tokens.RequestToken!, new CookieOptions
        {
            HttpOnly = false,
            SameSite = SameSiteMode.Lax,
            Secure = security.Value.RequireHttps,
            Path = "/",
            IsEssential = true,
        });

        var settings = github.Value;
        var organization = settings.IsConfigured ? settings.Organization : null;
        if (!settings.IsConfigured)
        {
            return Results.Ok(new MeResponse(false, null, false, false, null));
        }

        var session = await sessions.GetAsync(http, cancellationToken);
        switch (session.Status)
        {
            case SessionStatus.Active:
                var user = session.User!;
                return Results.Ok(new MeResponse(
                    true,
                    organization,
                    true,
                    false,
                    new AccountResponse(user.Id, user.Login, user.Name, user.DisplayName, user.AvatarUrl)));
            case SessionStatus.Revoked:
                // Say so once, and clear the cookie so the person can sign in with another account afterwards.
                await http.SignOutAsync(AuthSetup.SessionScheme);
                return Results.Problem(
                    type: RevokedProblemType,
                    title: "No longer a member of the organization",
                    detail: $"Only members of {organization} can use this app.",
                    statusCode: StatusCodes.Status403Forbidden,
                    extensions: new Dictionary<string, object?> { ["organization"] = organization });
            case SessionStatus.Stale:
                await http.SignOutAsync(AuthSetup.SessionScheme);
                return Results.Ok(new MeResponse(true, organization, false, true, null));
            default:
                return Results.Ok(new MeResponse(true, organization, false, false, null));
        }
    }

    // The unused token keeps this from binding as a RequestDelegate, which would discard the IResult.
    private static async Task<IResult> LogoutAsync(HttpContext http, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        await http.SignOutAsync(AuthSetup.SessionScheme);
        return Results.NoContent();
    }

    private static async Task AccessDeniedPageAsync(HttpContext http, IWebHostEnvironment environment)
    {
        http.Response.StatusCode = StatusCodes.Status403Forbidden;
        http.Response.Headers.CacheControl = "no-store";
        http.Response.ContentType = "text/html; charset=utf-8";

        var index = environment.WebRootFileProvider.GetFileInfo("index.html");
        if (index.Exists)
        {
            await http.Response.SendFileAsync(index);
            return;
        }

        await http.Response.WriteAsync(
            "<!doctype html><html lang=\"en\"><meta charset=\"utf-8\"><title>Access denied</title>"
            + "<body><h1>Access denied</h1><p>This app is only for members of the organization.</p></body></html>");
    }

    private sealed class AntiforgeryFilter(IAntiforgery antiforgery) : IEndpointFilter
    {
        public async ValueTask<object?> InvokeAsync(EndpointFilterInvocationContext context, EndpointFilterDelegate next)
        {
            ArgumentNullException.ThrowIfNull(context);
            ArgumentNullException.ThrowIfNull(next);

            try
            {
                await antiforgery.ValidateRequestAsync(context.HttpContext);
            }
            catch (AntiforgeryValidationException)
            {
                return Results.Problem(
                    title: "Invalid or missing CSRF token",
                    detail: "Send the XSRF-TOKEN cookie's value in the X-XSRF-TOKEN header.",
                    statusCode: StatusCodes.Status400BadRequest);
            }

            return await next(context);
        }
    }
}
