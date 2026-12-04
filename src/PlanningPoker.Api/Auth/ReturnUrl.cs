namespace PlanningPoker.Api.Auth;

/// <summary>The open-redirect check: after sign-in the browser may only be sent to a path on this site.</summary>
internal static class ReturnUrl
{
    public const string Default = "/";

    private const int MaxLength = 200;

    public static string Sanitize(string? candidate)
    {
        if (string.IsNullOrEmpty(candidate)
            || candidate.Length > MaxLength
            || candidate[0] != '/'
            || candidate.Length > 1 && candidate[1] is '/' or '\\'
            || candidate.Contains('\\', StringComparison.Ordinal)
            || candidate.Any(char.IsControl)
            || candidate.StartsWith("/api/", StringComparison.OrdinalIgnoreCase)
            || candidate.StartsWith("/hubs/", StringComparison.OrdinalIgnoreCase))
        {
            return Default;
        }

        // Must still be a relative reference once parsed (no scheme or host can sneak in).
        return Uri.TryCreate(candidate, UriKind.Relative, out _) ? candidate : Default;
    }
}
