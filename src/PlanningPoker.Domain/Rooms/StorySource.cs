namespace PlanningPoker.Domain.Rooms;

/// <summary>How a story was made.</summary>
public enum StorySource
{
    /// <summary>Typed in: a title and an optional description.</summary>
    Manual,

    /// <summary>From a GitHub issue or pull request link.</summary>
    GitHubIssue,
}

/// <summary>Whether a GitHub story is an issue or a pull request (GitHub's issue endpoints return both).</summary>
public enum IssueKind
{
    Issue,
    PullRequest,
}

/// <summary>GitHub's state of the issue or pull request.</summary>
public enum IssueState
{
    Open,
    Closed,
}

/// <summary>How the last conversation with GitHub about a story ended.</summary>
public enum GitHubFetchStatus
{
    Ok,

    /// <summary>404: the issue is gone from view, or the app cannot see the repository any more.</summary>
    NotFound,

    /// <summary>410: the issue was deleted.</summary>
    Gone,

    /// <summary>The last refresh could not reach GitHub or was refused; the cached copy is still shown.</summary>
    Error,
}
