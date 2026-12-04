using Microsoft.Extensions.Options;
using PlanningPoker.Api.Hosting;
using PlanningPoker.Domain.Rooms;

namespace PlanningPoker.Api.Rooms;

/// <summary>
/// Participant tokens travel in a per-room HTTP-only cookie, or as <c>Authorization: Bearer</c> for clients
/// that saved the token. Authority comes from the token's participant: the facilitator token belongs to the
/// participant whose role is Facilitator.
/// </summary>
internal static class ParticipantAuth
{
    public static readonly TimeSpan CookieLifetime = TimeSpan.FromDays(30);

    public static string CookieName(string code) => $"pp_{code}";

    public static void IssueCookie(HttpResponse response, string code, string token)
    {
        response.Cookies.Append(CookieName(code), token, new CookieOptions
        {
            HttpOnly = true,
            // Secure whenever the request arrived over HTTPS (forwarded headers make that true behind a
            // TLS-terminating proxy), and always when Security:RequireHttps is on.
            Secure = response.HttpContext.Request.IsHttps
                || response.HttpContext.RequestServices.GetRequiredService<IOptions<SecurityOptions>>().Value.RequireHttps,
            SameSite = SameSiteMode.Lax,
            Path = "/",
            MaxAge = CookieLifetime,
            IsEssential = true,
        });
    }

    /// <summary>The token presented for this room: the room's cookie first, then a Bearer header.</summary>
    public static string? ReadToken(HttpRequest request, string code)
    {
        if (request.Cookies.TryGetValue(CookieName(code), out var cookie) && !string.IsNullOrWhiteSpace(cookie))
        {
            return cookie;
        }

        var header = request.Headers.Authorization.ToString();
        const string scheme = "Bearer ";
        if (header.StartsWith(scheme, StringComparison.OrdinalIgnoreCase))
        {
            var bearer = header[scheme.Length..].Trim();
            return bearer.Length == 0 ? null : bearer;
        }

        return null;
    }

    public static string HashFor(string token) => ParticipantToken.Hash(token);
}
