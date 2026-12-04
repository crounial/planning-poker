using PlanningPoker.Api.Auth;

namespace PlanningPoker.Api.Rooms.GitHub;

/// <summary>Reads one issue with the installation token, getting a fresh token once if GitHub rejects the cached one.</summary>
internal sealed class GitHubIssueReader(InstallationTokenProvider installation, GitHubApiClient api)
{
    public async Task<GitHubIssueResult> ReadAsync(
        string owner,
        string repo,
        int number,
        string? etag,
        CancellationToken cancellationToken)
    {
        var token = await installation.GetTokenAsync(cancellationToken);
        if (!token.IsOk)
        {
            return new GitHubIssueResult(token.Outcome);
        }

        var result = await api.GetIssueAsync(token.Value!, owner, repo, number, etag, cancellationToken);
        if (result.Outcome != GitHubOutcome.Unauthorized)
        {
            return result;
        }

        await installation.InvalidateAsync(token.Value!, cancellationToken);
        token = await installation.GetTokenAsync(cancellationToken);
        return token.IsOk
            ? await api.GetIssueAsync(token.Value!, owner, repo, number, etag, cancellationToken)
            : new GitHubIssueResult(token.Outcome);
    }
}
