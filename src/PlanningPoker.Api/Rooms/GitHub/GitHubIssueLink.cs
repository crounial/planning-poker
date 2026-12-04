using System.Globalization;
using System.Text.RegularExpressions;

namespace PlanningPoker.Api.Rooms.GitHub;

internal enum LinkProblem
{
    None,
    Empty,

    /// <summary>Not something that looks like a GitHub issue or pull request.</summary>
    NotAnIssueLink,

    /// <summary>A link to some other host (including api.github.com, lookalikes and GitHub Enterprise Server).</summary>
    OtherHost,

    /// <summary>A github.com issue of an owner that is not the configured organization.</summary>
    WrongOrganization,

    /// <summary><c>#123</c> or <c>123</c> in a room that has no default repository.</summary>
    NeedsRepository,

    /// <summary>Not a repository name (for the room's default repository).</summary>
    NotARepository,
}

/// <summary>What a pasted link means, or why it is refused. <see cref="Owner"/>, <see cref="Repo"/> and <see cref="Number"/> are strictly validated.</summary>
internal sealed record GitHubIssueLink(LinkProblem Problem, string Owner = "", string Repo = "", int Number = 0)
{
    public bool IsValid => Problem == LinkProblem.None;

    /// <summary><c>owner/repo#123</c>, as shown on the story.</summary>
    public string Key => string.Create(CultureInfo.InvariantCulture, $"{Owner}/{Repo}#{Number}");

    /// <summary>The plain-words reason for a refused link.</summary>
    public string Message(string organization) => Problem switch
    {
        LinkProblem.Empty => "Paste a link to a GitHub issue or pull request.",
        LinkProblem.OtherHost => "Only github.com issue links are supported.",
        LinkProblem.WrongOrganization => $"Only issues in {organization} can be added.",
        LinkProblem.NeedsRepository => "Name the repository too: paste the link, or write it as owner/repo#123. Or set a default repository for this room and write just #123.",
        LinkProblem.NotARepository => "That is not a repository. Write it as owner/repo, or just the repository's name.",
        LinkProblem.NotAnIssueLink => "That is not a link to a GitHub issue or pull request. It should look like https://github.com/owner/repo/issues/123.",
        _ => string.Empty,
    };
}

/// <summary>
/// Turns what a person pasted into <c>owner/repo#number</c>, strictly. Nothing the person typed is ever fetched: the
/// server builds the API address itself from these three validated parts. The Angular app has the same rules for
/// instant feedback (<c>github-link.ts</c>); this one is the authority.
/// </summary>
internal static partial class GitHubIssueLinkParser
{
    public const int MaxInputLength = 2048;

    // GitHub's rules: an owner is letters, digits and single hyphens (at most 39); a repository is letters, digits,
    // dots, hyphens and underscores (at most 100), and is never "." or "..".
    [GeneratedRegex("^[A-Za-z0-9](?:[A-Za-z0-9-]{0,38})$", RegexOptions.CultureInvariant, matchTimeoutMilliseconds: 250)]
    private static partial Regex OwnerPattern();

    [GeneratedRegex("^[A-Za-z0-9._-]{1,100}$", RegexOptions.CultureInvariant, matchTimeoutMilliseconds: 250)]
    private static partial Regex RepoPattern();

    [GeneratedRegex("^[0-9]{1,10}$", RegexOptions.CultureInvariant, matchTimeoutMilliseconds: 250)]
    private static partial Regex NumberPattern();

    [GeneratedRegex("^([A-Za-z0-9-]{1,39})/([A-Za-z0-9._-]{1,100})#([0-9]{1,10})$", RegexOptions.CultureInvariant, matchTimeoutMilliseconds: 250)]
    private static partial Regex ShorthandPattern();

    [GeneratedRegex("^#?[0-9]{1,10}$", RegexOptions.CultureInvariant, matchTimeoutMilliseconds: 250)]
    private static partial Regex NumberOnlyPattern();

    /// <summary>Parses one link, <c>owner/repo#123</c>, or (with a default repository) <c>#123</c> or <c>123</c>.</summary>
    /// <param name="input">What was pasted.</param>
    /// <param name="organization">The only owner that is accepted.</param>
    /// <param name="defaultRepository">The room's default <c>owner/repo</c>, if it has one.</param>
    /// <returns>The issue, or why it is refused.</returns>
    public static GitHubIssueLink Parse(string? input, string organization, string? defaultRepository = null)
    {
        var text = (input ?? string.Empty).Trim();
        if (text.Length == 0)
        {
            return new GitHubIssueLink(LinkProblem.Empty);
        }

        // One link only: no whitespace or control characters inside, and a sane length.
        if (text.Length > MaxInputLength || text.Any(c => char.IsWhiteSpace(c) || char.IsControl(c)))
        {
            return new GitHubIssueLink(LinkProblem.NotAnIssueLink);
        }

        if (NumberOnlyPattern().IsMatch(text))
        {
            if (defaultRepository is not null && SplitRepository(defaultRepository) is var (owner, repo))
            {
                return Build(owner, repo, text.TrimStart('#'), organization);
            }

            return new GitHubIssueLink(LinkProblem.NeedsRepository);
        }

        var shorthand = ShorthandPattern().Match(text);
        if (shorthand.Success)
        {
            return Build(shorthand.Groups[1].Value, shorthand.Groups[2].Value, shorthand.Groups[3].Value, organization);
        }

        return ParseUrl(text, organization);
    }

    /// <summary>
    /// What a person typed as a room's default repository: <c>repo</c> (in the organization), <c>owner/repo</c>, or a
    /// github.com link to the repository. Returns the canonical <c>owner/repo</c>, or the problem.
    /// </summary>
    public static (string? Repository, string? Message) ParseRepository(string? input, string organization)
    {
        var text = (input ?? string.Empty).Trim().TrimEnd('/');
        if (text.Length == 0 || text.Length > MaxInputLength || text.Any(c => char.IsWhiteSpace(c) || char.IsControl(c)))
        {
            return (null, new GitHubIssueLink(LinkProblem.NotARepository).Message(organization));
        }

        string owner;
        string repo;
        if (text.Contains("://", StringComparison.Ordinal)
            || text.StartsWith("github.com/", StringComparison.OrdinalIgnoreCase)
            || text.StartsWith("www.github.com/", StringComparison.OrdinalIgnoreCase))
        {
            var candidate = text.Contains("://", StringComparison.Ordinal) ? text : "https://" + text;
            if (!Uri.TryCreate(candidate, UriKind.Absolute, out var uri)
                || !(uri.Host.Equals("github.com", StringComparison.OrdinalIgnoreCase)
                    || uri.Host.Equals("www.github.com", StringComparison.OrdinalIgnoreCase))
                || (uri.Scheme != Uri.UriSchemeHttps && uri.Scheme != Uri.UriSchemeHttp)
                || !string.IsNullOrEmpty(uri.UserInfo)
                || !uri.IsDefaultPort)
            {
                return (null, new GitHubIssueLink(LinkProblem.OtherHost).Message(organization));
            }

            var segments = uri.AbsolutePath.Split('/', StringSplitOptions.RemoveEmptyEntries);
            if (segments.Length != 2)
            {
                return (null, new GitHubIssueLink(LinkProblem.NotARepository).Message(organization));
            }

            (owner, repo) = (segments[0], segments[1]);
        }
        else if (text.Contains('/', StringComparison.Ordinal))
        {
            var parts = text.Split('/');
            if (parts.Length != 2)
            {
                return (null, new GitHubIssueLink(LinkProblem.NotARepository).Message(organization));
            }

            (owner, repo) = (parts[0], parts[1]);
        }
        else
        {
            (owner, repo) = (organization, text);
        }

        if (!OwnerPattern().IsMatch(owner) || !RepoPattern().IsMatch(repo) || repo is "." or "..")
        {
            return (null, new GitHubIssueLink(LinkProblem.NotARepository).Message(organization));
        }

        return owner.Equals(organization, StringComparison.OrdinalIgnoreCase)
            ? (owner + "/" + repo, null)
            : (null, new GitHubIssueLink(LinkProblem.WrongOrganization).Message(organization));
    }

    private static (string Owner, string Repo)? SplitRepository(string repository)
    {
        var parts = repository.Split('/');
        return parts.Length == 2 && OwnerPattern().IsMatch(parts[0]) && RepoPattern().IsMatch(parts[1])
            ? (parts[0], parts[1])
            : null;
    }

    private static GitHubIssueLink ParseUrl(string text, string organization)
    {
        var candidate = text;
        if (!text.Contains("://", StringComparison.Ordinal))
        {
            // "github.com/o/r/issues/1" with no scheme. Anything else without a scheme is not a link.
            if (!text.StartsWith("github.com/", StringComparison.OrdinalIgnoreCase)
                && !text.StartsWith("www.github.com/", StringComparison.OrdinalIgnoreCase))
            {
                return LooksLikeAnotherHost(text)
                    ? new GitHubIssueLink(LinkProblem.OtherHost)
                    : new GitHubIssueLink(LinkProblem.NotAnIssueLink);
            }

            candidate = "https://" + text;
        }

        if (!Uri.TryCreate(candidate, UriKind.Absolute, out var uri))
        {
            return new GitHubIssueLink(LinkProblem.NotAnIssueLink);
        }

        // Exactly github.com or www.github.com over http(s), no user info, no odd port. api.github.com, lookalikes
        // (github.com.evil.example, unicode lookalikes) and Enterprise Server hosts all fail here.
        var host = uri.Host;
        var plainHost = host.Equals("github.com", StringComparison.OrdinalIgnoreCase)
            || host.Equals("www.github.com", StringComparison.OrdinalIgnoreCase);
        if (!plainHost
            || (uri.Scheme != Uri.UriSchemeHttps && uri.Scheme != Uri.UriSchemeHttp)
            || !string.IsNullOrEmpty(uri.UserInfo)
            || !uri.IsDefaultPort)
        {
            return new GitHubIssueLink(LinkProblem.OtherHost);
        }

        // Raw path segments, so %2e%2e and friends never match a pattern. The query and fragment are ignored.
        var path = uri.AbsolutePath;
        var segments = path.Split('/', StringSplitOptions.RemoveEmptyEntries);
        if (segments.Length < 4)
        {
            return new GitHubIssueLink(LinkProblem.NotAnIssueLink);
        }

        var kind = segments[2];
        var allowedTail = kind switch
        {
            "issues" => segments.Length == 4,
            "pull" => segments.Length == 4 || (segments.Length == 5 && segments[4] is "files" or "commits" or "checks"),
            _ => false,
        };
        if (!allowedTail)
        {
            return new GitHubIssueLink(LinkProblem.NotAnIssueLink);
        }

        return Build(segments[0], segments[1], segments[3], organization);
    }

    private static bool LooksLikeAnotherHost(string text)
    {
        var firstSegment = text.Split('/', '?', '#')[0];
        return firstSegment.Contains('.', StringComparison.Ordinal) && !ShorthandPattern().IsMatch(text);
    }

    private static GitHubIssueLink Build(string owner, string repo, string number, string organization)
    {
        if (!OwnerPattern().IsMatch(owner)
            || !RepoPattern().IsMatch(repo)
            || repo is "." or ".."
            || !NumberPattern().IsMatch(number)
            || !int.TryParse(number, NumberStyles.None, CultureInfo.InvariantCulture, out var parsed)
            || parsed < 1)
        {
            return new GitHubIssueLink(LinkProblem.NotAnIssueLink);
        }

        return owner.Equals(organization, StringComparison.OrdinalIgnoreCase)
            ? new GitHubIssueLink(LinkProblem.None, owner, repo, parsed)
            : new GitHubIssueLink(LinkProblem.WrongOrganization);
    }
}
