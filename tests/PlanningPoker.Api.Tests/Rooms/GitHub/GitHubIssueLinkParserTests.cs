using PlanningPoker.Api.Rooms.GitHub;

namespace PlanningPoker.Api.Tests.Rooms.GitHub;

public sealed class GitHubIssueLinkParserTests
{
    private const string Org = "fake-org";

    public static TheoryData<string, string, string, int> Accepted => new()
    {
        { "https://github.com/fake-org/app/issues/12", "fake-org", "app", 12 },
        { "  https://github.com/fake-org/app/issues/12  ", "fake-org", "app", 12 },
        { "https://github.com/fake-org/app/issues/12/", "fake-org", "app", 12 },
        { "https://github.com/fake-org/app/issues/12#issuecomment-99", "fake-org", "app", 12 },
        { "https://github.com/fake-org/app/issues/12?notification_referrer_id=abc", "fake-org", "app", 12 },
        { "http://github.com/fake-org/app/issues/12", "fake-org", "app", 12 },
        { "https://www.github.com/fake-org/app/issues/12", "fake-org", "app", 12 },
        { "https://GITHUB.COM/Fake-Org/App/issues/12", "Fake-Org", "App", 12 },
        { "github.com/fake-org/app/issues/12", "fake-org", "app", 12 },
        { "www.github.com/fake-org/app/issues/12", "fake-org", "app", 12 },
        { "https://github.com/fake-org/app/pull/5", "fake-org", "app", 5 },
        { "https://github.com/fake-org/app/pull/5/files", "fake-org", "app", 5 },
        { "https://github.com/fake-org/app/pull/5/commits", "fake-org", "app", 5 },
        { "https://github.com/fake-org/app/pull/5/files#diff-abc", "fake-org", "app", 5 },
        { "fake-org/app#7", "fake-org", "app", 7 },
        { "FAKE-ORG/app#7", "FAKE-ORG", "app", 7 },
        { "https://github.com/fake-org/app.js/issues/3", "fake-org", "app.js", 3 },
        { "https://github.com/fake-org/_under_score-dash.repo/issues/3", "fake-org", "_under_score-dash.repo", 3 },
        { "https://github.com/fake-org/app/issues/2147483647", "fake-org", "app", int.MaxValue },
    };

    [Theory]
    [MemberData(nameof(Accepted))]
    public void A_link_to_an_issue_or_pull_request_in_the_organization_is_understood(string input, string owner, string repo, int number)
    {
        var link = GitHubIssueLinkParser.Parse(input, Org);

        Assert.True(link.IsValid);
        Assert.Equal(owner, link.Owner);
        Assert.Equal(repo, link.Repo);
        Assert.Equal(number, link.Number);
        Assert.Equal($"{owner}/{repo}#{number}", link.Key);
    }

    public static TheoryData<string?, string> Refused => new()
    {
        { null, "Empty" },
        { "", "Empty" },
        { "   \t ", "Empty" },

        // Needs the room's default repository (when it has none).
        { "12", "NeedsRepository" },
        { "#12", "NeedsRepository" },

        // Other hosts, however similar they look.
        { "https://api.github.com/repos/fake-org/app/issues/1", "OtherHost" },
        { "https://github.com.evil.example/fake-org/app/issues/1", "OtherHost" },
        { "https://evil.example/fake-org/app/issues/1", "OtherHost" },
        { "https://evilgithub.com/fake-org/app/issues/1", "OtherHost" },
        { "https://gist.github.com/fake-org/app/issues/1", "OtherHost" },
        { "https://github.example.com/fake-org/app/issues/1", "OtherHost" },
        { "https://user:secret@github.com/fake-org/app/issues/1", "OtherHost" },
        { "https://github.com:8443/fake-org/app/issues/1", "OtherHost" },
        { "ftp://github.com/fake-org/app/issues/1", "OtherHost" },
        { "file://github.com/fake-org/app/issues/1", "OtherHost" },
        { "https://githuƄ.com/fake-org/app/issues/1", "OtherHost" },
        { "evil.example/fake-org/app/issues/1", "OtherHost" },

        // Another owner, including the shorthand.
        { "https://github.com/other-org/app/issues/1", "WrongOrganization" },
        { "other-org/app#1", "WrongOrganization" },
        { "https://github.com/fake-org-2/app/issues/1", "WrongOrganization" },

        // Not an issue or pull request.
        { "https://github.com/fake-org/app", "NotAnIssueLink" },
        { "https://github.com/fake-org", "NotAnIssueLink" },
        { "https://github.com/fake-org/app/discussions/1", "NotAnIssueLink" },
        { "https://github.com/fake-org/app/issues", "NotAnIssueLink" },
        { "https://github.com/fake-org/app/issues/new", "NotAnIssueLink" },
        { "https://github.com/fake-org/app/issues/abc", "NotAnIssueLink" },
        { "https://github.com/fake-org/app/issues/0", "NotAnIssueLink" },
        { "https://github.com/fake-org/app/issues/-1", "NotAnIssueLink" },
        { "https://github.com/fake-org/app/issues/1.5", "NotAnIssueLink" },
        { "https://github.com/fake-org/app/issues/2147483648", "NotAnIssueLink" },
        { "https://github.com/fake-org/app/issues/99999999999999999999", "NotAnIssueLink" },
        { "https://github.com/fake-org/app/issues/1/extra", "NotAnIssueLink" },
        { "https://github.com/fake-org/app/pull/5/files/extra", "NotAnIssueLink" },
        { "https://github.com/fake-org/app/pull/5/unknown", "NotAnIssueLink" },
        { "https://github.com/fake-org/../issues/1", "NotAnIssueLink" },
        { "https://github.com/fake-org/%2e%2e/issues/1", "NotAnIssueLink" },
        { "https://github.com/fake-org/./issues/1", "NotAnIssueLink" },
        { "https://github.com/fake-org/app%2Fx/issues/1", "NotAnIssueLink" },
        { "https://github.com/-fake-org/app/issues/1", "NotAnIssueLink" },
        { "https://github.com/fake_org/app/issues/1", "NotAnIssueLink" },
        { "https://github.com/fake-org/ap p/issues/1", "NotAnIssueLink" },
        { "fake-org/app#0", "NotAnIssueLink" },
        { "fake-org/app#abc", "NotAnIssueLink" },
        { "fake-org/../x#1", "NotAnIssueLink" },
        { "fake-org/..#1", "NotAnIssueLink" },
        { "-fake-org/app#1", "NotAnIssueLink" },
        { "fake-org/app#1#2", "NotAnIssueLink" },
        { "javascript:alert(1)", "NotAnIssueLink" },
        { "data:text/html,<script>alert(1)</script>", "NotAnIssueLink" },
        { "just some words", "NotAnIssueLink" },

        // More than one link, or characters that have no business in a link.
        { "https://github.com/fake-org/app/issues/1 https://github.com/fake-org/app/issues/2", "NotAnIssueLink" },
        { "https://github.com/fake-org/app/issues/1\nhttps://github.com/fake-org/app/issues/2", "NotAnIssueLink" },
        { "https://github.com/fake-org/app/issues/1\0", "NotAnIssueLink" },
        { "https://github.com/fake-org/app/issues/1\u202e", "NotAnIssueLink" },
    };

    [Theory]
    [MemberData(nameof(Refused))]
    public void Anything_else_is_refused_with_the_reason(string? input, string expected)
    {
        var link = GitHubIssueLinkParser.Parse(input, Org);

        Assert.Equal(expected, link.Problem.ToString());
        Assert.False(link.IsValid);
        Assert.NotEmpty(link.Message(Org));
    }

    [Fact]
    public void A_very_long_input_is_refused_without_work()
    {
        var link = GitHubIssueLinkParser.Parse("https://github.com/fake-org/app/issues/1?" + new string('a', 5000), Org);

        Assert.Equal(nameof(LinkProblem.NotAnIssueLink), link.Problem.ToString());
    }

    [Fact]
    public void The_messages_are_the_plain_words_the_plan_promises()
    {
        Assert.Equal("Only github.com issue links are supported.", GitHubIssueLinkParser.Parse("https://evil.example/a/b/issues/1", Org).Message(Org));
        Assert.Equal("Only issues in fake-org can be added.", GitHubIssueLinkParser.Parse("other/app#1", Org).Message(Org));
    }

    [Theory]
    [InlineData("#12", 12)]
    [InlineData("12", 12)]
    [InlineData("  #7 ", 7)]
    public void A_bare_number_means_the_rooms_default_repository(string input, int number)
    {
        var link = GitHubIssueLinkParser.Parse(input, Org, "fake-org/app");

        Assert.True(link.IsValid);
        Assert.Equal($"fake-org/app#{number}", link.Key);
    }

    [Theory]
    [InlineData("#0")]
    [InlineData("#99999999999")]
    public void A_bare_number_still_has_to_be_a_real_issue_number(string input)
    {
        var link = GitHubIssueLinkParser.Parse(input, Org, "fake-org/app");

        Assert.Equal(nameof(LinkProblem.NotAnIssueLink), link.Problem.ToString());
    }

    [Fact]
    public void A_full_link_ignores_the_default_repository()
    {
        var link = GitHubIssueLinkParser.Parse("https://github.com/fake-org/other/issues/3", Org, "fake-org/app");

        Assert.Equal("fake-org/other#3", link.Key);
    }

    [Theory]
    [InlineData("app", "fake-org/app")]
    [InlineData("fake-org/app", "fake-org/app")]
    [InlineData("FAKE-ORG/App", "FAKE-ORG/App")]
    [InlineData("  fake-org/app/  ", "fake-org/app")]
    [InlineData("github.com/fake-org/app", "fake-org/app")]
    [InlineData("https://github.com/fake-org/app", "fake-org/app")]
    [InlineData("http://www.github.com/fake-org/app/", "fake-org/app")]
    [InlineData("app.js", "fake-org/app.js")]
    public void A_repository_can_be_written_as_a_name_a_slug_or_a_link(string input, string expected)
    {
        var (repository, message) = GitHubIssueLinkParser.ParseRepository(input, Org);

        Assert.Equal(expected, repository);
        Assert.Null(message);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("a b")]
    [InlineData("..")]
    [InlineData("fake-org/..")]
    [InlineData("a/b/c")]
    [InlineData("-bad/app")]
    [InlineData("fake-org/app/issues")]
    [InlineData("https://github.com/fake-org/app/issues/1")]
    [InlineData("other-org/app")]
    [InlineData("https://github.com/other-org/app")]
    [InlineData("https://gitlab.com/fake-org/app")]
    [InlineData("https://github.com.evil.example/fake-org/app")]
    [InlineData("https://user@github.com/fake-org/app")]
    public void Anything_that_is_not_a_repository_of_the_organization_is_refused_with_a_reason(string? input)
    {
        var (repository, message) = GitHubIssueLinkParser.ParseRepository(input, Org);

        Assert.Null(repository);
        Assert.NotEmpty(message!);
    }
}
