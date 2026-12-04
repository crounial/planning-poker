using System.Security.Claims;
using System.Text;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.OAuth;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.Extensions.Options;

namespace PlanningPoker.Api.Auth;

/// <summary>
/// The three moments of the GitHub sign-in that need our code: the ticket (identity and the membership check),
/// a failure (including a refusal) and the user pressing Cancel at GitHub. Refusals and failures never issue a
/// session cookie; they redirect to the access-denied page.
/// </summary>
internal sealed class GitHubOAuthEvents : OAuthEvents
{
    internal const string SelectAccountItem = "select_account";

    public override Task RedirectToAuthorizationEndpoint(RedirectContext<OAuthOptions> context)
    {
        ArgumentNullException.ThrowIfNull(context);

        var target = context.RedirectUri;
        if (context.Properties.Items.ContainsKey(SelectAccountItem))
        {
            target = QueryHelpers.AddQueryString(target, "prompt", "select_account");
        }

        context.Response.Redirect(target);
        return Task.CompletedTask;
    }

    public override async Task CreatingTicket(OAuthCreatingTicketContext context)
    {
        ArgumentNullException.ThrowIfNull(context);

        var services = context.HttpContext.RequestServices;
        var clock = services.GetRequiredService<TimeProvider>();
        var settings = services.GetRequiredService<IOptions<GitHubOptions>>().Value;
        var signIn = services.GetRequiredService<GitHubSignInService>();

        var outcome = await signIn.SignInAsync(context.AccessToken ?? string.Empty, context.HttpContext.RequestAborted);
        if (outcome.User is not { } user)
        {
            throw new SignInRefusedException(outcome.Reason ?? DenialReason.Unavailable, outcome.Login);
        }

        // The session carries our own id and nothing else: no token, no login, no email.
        context.Principal = new ClaimsPrincipal(new ClaimsIdentity(
            [new Claim(ClaimTypes.NameIdentifier, user.Id.ToString())],
            AuthSetup.SessionScheme));

        var now = clock.GetUtcNow();
        context.Properties.IsPersistent = false;
        context.Properties.IssuedUtc = now;
        context.Properties.ExpiresUtc = now + settings.SessionLifetime;
        await base.CreatingTicket(context);
    }

    public override Task RemoteFailure(RemoteFailureContext context)
    {
        ArgumentNullException.ThrowIfNull(context);

        var refused = context.Failure as SignInRefusedException;
        context.Response.Redirect(AccessDeniedUrl(refused?.Reason ?? DenialReason.Unavailable, refused?.Login));
        context.HandleResponse();
        return Task.CompletedTask;
    }

    public override Task AccessDenied(AccessDeniedContext context)
    {
        ArgumentNullException.ThrowIfNull(context);

        // The person pressed Cancel at GitHub.
        context.Response.Redirect("/access-denied?reason=cancelled");
        context.HandleResponse();
        return Task.CompletedTask;
    }

    internal static string ReasonName(DenialReason reason) => reason switch
    {
        DenialReason.NotMember => "not-member",
        DenialReason.Pending => "pending",
        DenialReason.BillingManager => "billing-manager",
        DenialReason.Blocked => "blocked",
        _ => "unavailable",
    };

    internal static string AccessDeniedUrl(DenialReason reason, string? login)
    {
        var url = new StringBuilder("/access-denied?reason=").Append(ReasonName(reason));
        if (!string.IsNullOrEmpty(login) && GitHubOptions.OrganizationPattern().IsMatch(login))
        {
            // Logins and organization names share the same character rules, so the same check keeps this tidy.
            url.Append("&login=").Append(Uri.EscapeDataString(login));
        }

        return url.ToString();
    }
}
