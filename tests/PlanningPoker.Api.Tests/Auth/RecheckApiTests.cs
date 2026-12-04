using System.Net;
using Microsoft.Extensions.DependencyInjection;
using PlanningPoker.Api.Auth;
using PlanningPoker.Api.Tests.Persistence;
using PlanningPoker.Domain.Users;

namespace PlanningPoker.Api.Tests.Auth;

[Collection(SqlServerCollectionDefinition.Name)]
public sealed class RecheckApiTests(SqlServerFixture sql)
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private static async Task<MembershipCheckSummary> RunCheckAsync(GitHubHost host)
    {
        await using var scope = host.Api.Services.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<MembershipChecker>().RunOnceAsync(Token);
    }

    [Fact]
    public async Task A_member_who_is_still_in_the_organization_is_confirmed_and_keeps_the_session()
    {
        await using var host = await GitHubHost.StartAsync(sql, manualClock: true);
        using var attempt = await host.SignInAsync("ada", cancellationToken: Token);
        host.Clock!.Advance(TimeSpan.FromMinutes(15));

        var summary = await RunCheckAsync(host);

        Assert.Equal(new MembershipCheckSummary(1, 1, 0, 0), summary);
        var user = Assert.Single(await SignInApiTests.UsersAsync(host));
        Assert.Equal(host.Clock.GetUtcNow(), user.MembershipCheckedAt);
        Assert.True((await SignInApiTests.MeAsync(attempt.Client)).GetProperty("signedIn").GetBoolean());
        Assert.Contains(host.GitHub.Requests, r => r.Method == "GET" && r.Path == "/orgs/fake-org/members/ada");
    }

    [Fact]
    public async Task A_member_removed_from_the_organization_is_revoked_on_the_next_check_and_the_cookie_stops_working()
    {
        var listener = new RecordingListener();
        await using var host = await GitHubHost.StartAsync(
            sql, services: s => s.AddSingleton<ISessionRevocationListener>(listener));
        using var ada = await host.SignInAsync("ada", cancellationToken: Token);
        using var grace = await host.SignInAsync("grace", cancellationToken: Token);
        host.GitHub.RemoveFromOrganization("ada");

        var summary = await RunCheckAsync(host);

        Assert.Equal(new MembershipCheckSummary(2, 1, 1, 0), summary);
        var users = await SignInApiTests.UsersAsync(host);
        Assert.Equal(MembershipState.Revoked, users.Single(u => u.Login == "ada").MembershipState);
        Assert.Equal(MembershipState.Active, users.Single(u => u.Login == "grace").MembershipState);
        Assert.Equal([users.Single(u => u.Login == "ada").Id], listener.Revoked);

        using var refused = await ada.Client.GetAsync("/api/auth/me", Token);
        Assert.Equal(HttpStatusCode.Forbidden, refused.StatusCode);
        var problem = await refused.Content.ReadAsStringAsync(Token);
        Assert.Contains("not-an-org-member", problem, StringComparison.Ordinal);
        Assert.Contains("\"organization\":\"fake-org\"", problem, StringComparison.Ordinal);
        Assert.True((await SignInApiTests.MeAsync(grace.Client)).GetProperty("signedIn").GetBoolean());

        // That answer cleared the cookie: the next request is simply signed out (and can sign in as someone else).
        Assert.False((await SignInApiTests.MeAsync(ada.Client)).GetProperty("signedIn").GetBoolean());

        // A revoked member is not checked again.
        Assert.Equal(1, (await RunCheckAsync(host)).Checked);
    }

    [Theory]
    [InlineData("Redirect")]
    [InlineData("Forbidden")]
    [InlineData("ServerError")]
    [InlineData("RateLimited")]
    public async Task An_answer_that_does_not_settle_membership_keeps_the_user_and_is_counted_as_unknown(string answer)
    {
        await using var host = await GitHubHost.StartAsync(sql, manualClock: true);
        using var attempt = await host.SignInAsync("ada", cancellationToken: Token);
        var signedInAt = Assert.Single(await SignInApiTests.UsersAsync(host)).MembershipCheckedAt;
        host.GitHub["ada"].OrgCheck = Enum.Parse<FakeOrgCheck>(answer);
        host.Clock!.Advance(TimeSpan.FromMinutes(15));

        var summary = await RunCheckAsync(host);

        Assert.Equal(new MembershipCheckSummary(1, 0, 0, 1), summary);
        var user = Assert.Single(await SignInApiTests.UsersAsync(host));
        Assert.Equal(MembershipState.Active, user.MembershipState);
        Assert.Equal(signedInAt, user.MembershipCheckedAt);
        Assert.True((await SignInApiTests.MeAsync(attempt.Client)).GetProperty("signedIn").GetBoolean());
    }

    [Fact]
    public async Task A_member_who_cannot_be_confirmed_for_longer_than_the_grace_period_has_to_sign_in_again()
    {
        await using var host = await GitHubHost.StartAsync(sql, manualClock: true);
        using var attempt = await host.SignInAsync("ada", cancellationToken: Token);
        host.GitHub["ada"].OrgCheck = FakeOrgCheck.ServerError;

        host.Clock!.Advance(TimeSpan.FromMinutes(119));
        Assert.True((await SignInApiTests.MeAsync(attempt.Client)).GetProperty("signedIn").GetBoolean());

        host.Clock.Advance(TimeSpan.FromMinutes(2));
        var me = await SignInApiTests.MeAsync(attempt.Client);

        Assert.False(me.GetProperty("signedIn").GetBoolean());
        Assert.True(me.GetProperty("sessionEnded").GetBoolean());
        // Not removed from the organization, so signing in again works.
        host.GitHub["ada"].OrgCheck = FakeOrgCheck.Member;
        using var again = await host.SignInAsync("ada", cancellationToken: Token);
        Assert.True((await SignInApiTests.MeAsync(again.Client)).GetProperty("signedIn").GetBoolean());
    }

    [Fact]
    public async Task Each_successful_check_restarts_the_grace_period()
    {
        await using var host = await GitHubHost.StartAsync(sql, manualClock: true);
        using var attempt = await host.SignInAsync("ada", cancellationToken: Token);

        host.Clock!.Advance(TimeSpan.FromMinutes(90));
        await RunCheckAsync(host);
        host.Clock.Advance(TimeSpan.FromMinutes(90));

        Assert.True((await SignInApiTests.MeAsync(attempt.Client)).GetProperty("signedIn").GetBoolean());
    }

    [Fact]
    public async Task A_rejected_installation_token_is_replaced_once_and_the_check_goes_through()
    {
        await using var host = await GitHubHost.StartAsync(sql, manualClock: true);
        using var attempt = await host.SignInAsync("ada", cancellationToken: Token);
        await RunCheckAsync(host);
        Assert.Equal(1, host.GitHub.InstallationTokensCreated);
        host.GitHub.ExpireInstallationTokens();
        host.Clock!.Advance(TimeSpan.FromMinutes(15));

        var summary = await RunCheckAsync(host);

        Assert.Equal(new MembershipCheckSummary(1, 1, 0, 0), summary);
        Assert.Equal(2, host.GitHub.InstallationTokensCreated);
    }

    [Fact]
    public async Task Users_whose_session_must_already_be_over_are_not_checked()
    {
        await using var host = await GitHubHost.StartAsync(sql, manualClock: true);
        using var attempt = await host.SignInAsync("ada", cancellationToken: Token);

        host.Clock!.Advance(TimeSpan.FromHours(9));

        Assert.Equal(0, (await RunCheckAsync(host)).Checked);
        Assert.DoesNotContain(host.GitHub.Requests, r => r.Path.StartsWith("/orgs/fake-org/members/", StringComparison.Ordinal));
    }

    [Fact]
    public async Task When_the_app_has_no_private_key_sign_in_still_works_and_nothing_is_rechecked_or_expired_early()
    {
        await using var host = await GitHubHost.StartAsync(sql, manualClock: true, withPrivateKey: false);
        using var attempt = await host.SignInAsync("ada", cancellationToken: Token);

        host.Clock!.Advance(TimeSpan.FromHours(5));
        var summary = await RunCheckAsync(host);

        Assert.Equal(new MembershipCheckSummary(1, 0, 0, 1), summary);
        Assert.True((await SignInApiTests.MeAsync(attempt.Client)).GetProperty("signedIn").GetBoolean());
        Assert.DoesNotContain(host.GitHub.Requests, r => r.Path.StartsWith("/app/", StringComparison.Ordinal));
    }

    [Fact]
    public async Task The_background_service_runs_the_check_on_its_interval()
    {
        await using var host = await GitHubHost.StartAsync(sql, settings: new Dictionary<string, string?>
        {
            ["GitHub:ReCheckInterval"] = "00:00:01",
        });
        using var attempt = await host.SignInAsync("ada", cancellationToken: Token);
        host.GitHub.RemoveFromOrganization("ada");

        var deadline = DateTime.UtcNow.AddSeconds(15);
        var revoked = false;
        while (!revoked && DateTime.UtcNow < deadline)
        {
            await Task.Delay(250, Token);
            revoked = (await SignInApiTests.UsersAsync(host)).Single().MembershipState == MembershipState.Revoked;
        }

        Assert.True(revoked, "the periodic check should have revoked the removed member");
    }

    private sealed class RecordingListener : ISessionRevocationListener
    {
        public List<Guid> Revoked { get; } = [];

        public ValueTask UserRevokedAsync(Guid userId, CancellationToken cancellationToken)
        {
            Revoked.Add(userId);
            return ValueTask.CompletedTask;
        }
    }
}
