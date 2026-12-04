namespace PlanningPoker.Api.Auth;

/// <summary>
/// Thrown inside the OAuth callback to stop the cookie being issued. The OAuth handler turns an exception from
/// <c>CreatingTicket</c> into a remote failure, which <see cref="GitHubOAuthEvents"/> answers with a redirect to the
/// access-denied page.
/// </summary>
internal sealed class SignInRefusedException : Exception
{
    public SignInRefusedException()
        : this(DenialReason.Unavailable, null)
    {
    }

    public SignInRefusedException(string message)
        : base(message)
    {
    }

    public SignInRefusedException(string message, Exception innerException)
        : base(message, innerException)
    {
    }

    public SignInRefusedException(DenialReason reason, string? login)
        : base("Sign-in was refused.")
    {
        Reason = reason;
        Login = login;
    }

    public DenialReason Reason { get; }

    public string? Login { get; }
}
