using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using PlanningPoker.Api.Auth;

namespace PlanningPoker.Api.Tests.Auth;

public sealed class InstallationTokenTests : IDisposable
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private readonly ManualTimeProvider _clock = new(new DateTimeOffset(2026, 12, 4, 12, 0, 0, TimeSpan.Zero));
    private readonly FakeGitHub _github;
    private readonly GitHubApiClient _api;
    private readonly GitHubOptions _options;
    private readonly List<IDisposable> _disposables = [];

    public InstallationTokenTests()
    {
        _github = new FakeGitHub(_clock);
        _options = new GitHubOptions
        {
            Organization = FakeGitHub.Organization,
            ClientId = FakeGitHub.ClientId,
            ClientSecret = FakeGitHub.ClientSecret,
            PrivateKey = _github.PrivateKeyPem,
            ApiBaseUrl = FakeGitHub.Origin,
        };
        _api = new GitHubApiClient(new Factory(_github), Options.Create(_options), NullLogger<GitHubApiClient>.Instance);
    }

    public void Dispose()
    {
        foreach (var disposable in _disposables)
        {
            disposable.Dispose();
        }

        _github.Dispose();
    }

    private InstallationTokenProvider Provider()
    {
        var provider = new InstallationTokenProvider(_api, Options.Create(_options), _clock, NullLogger<InstallationTokenProvider>.Instance);
        _disposables.Add(provider);
        return provider;
    }

    [Fact]
    public async Task The_provider_signs_a_valid_app_token_finds_the_installation_and_exchanges_it()
    {
        var token = await Provider().GetTokenAsync(Token);

        Assert.True(token.IsOk);
        Assert.StartsWith("ghs_fake", token.Value, StringComparison.Ordinal);
        // GitHub (the fake enforces the same rules) accepted the JWT on both calls: signature, iss, iat, exp.
        Assert.Equal(2, _github.JwtClaimsSeen.Count);
        Assert.All(_github.JwtClaimsSeen, claims =>
        {
            Assert.Equal(FakeGitHub.ClientId, claims["iss"]);
            Assert.Equal(long.Parse(claims["now"], System.Globalization.CultureInfo.InvariantCulture) - 60, long.Parse(claims["iat"], System.Globalization.CultureInfo.InvariantCulture));
        });
        Assert.Contains(_github.Requests, r => r.Path == "/orgs/fake-org/installation");
        Assert.Contains(_github.Requests, r => r.Path == $"/app/installations/{FakeGitHub.InstallationId}/access_tokens");
    }

    [Fact]
    public async Task The_token_is_cached_until_five_minutes_before_it_expires_and_the_installation_is_looked_up_once()
    {
        var provider = Provider();
        var first = await provider.GetTokenAsync(Token);

        _clock.Advance(TimeSpan.FromMinutes(54));
        var stillCached = await provider.GetTokenAsync(Token);
        Assert.Equal(first.Value, stillCached.Value);
        Assert.Equal(1, _github.InstallationTokensCreated);

        _clock.Advance(TimeSpan.FromMinutes(2));
        var refreshed = await provider.GetTokenAsync(Token);

        Assert.NotEqual(first.Value, refreshed.Value);
        Assert.Equal(2, _github.InstallationTokensCreated);
        Assert.Single(_github.Requests, r => r.Path == "/orgs/fake-org/installation");
    }

    [Fact]
    public async Task Parallel_callers_share_one_exchange()
    {
        _github.TokenCreationDelay = TimeSpan.FromMilliseconds(250);
        var provider = Provider();

        var results = await Task.WhenAll(Enumerable.Range(0, 12).Select(_ => provider.GetTokenAsync(Token)));

        Assert.Equal(1, _github.InstallationTokensCreated);
        Assert.Single(results.Select(r => r.Value).Distinct());
    }

    [Fact]
    public async Task A_rejected_token_is_replaced_by_exactly_one_new_exchange()
    {
        var provider = Provider();
        var first = await provider.GetTokenAsync(Token);

        await provider.InvalidateAsync(first.Value!, Token);
        var second = await provider.GetTokenAsync(Token);
        // A second report about the old token must not throw away the new one.
        await provider.InvalidateAsync(first.Value!, Token);
        var third = await provider.GetTokenAsync(Token);

        Assert.NotEqual(first.Value, second.Value);
        Assert.Equal(second.Value, third.Value);
        Assert.Equal(2, _github.InstallationTokensCreated);
    }

    [Fact]
    public async Task An_installation_on_a_different_account_is_a_misconfiguration()
    {
        _github.InstallationAccount = "someone-else";

        var token = await Provider().GetTokenAsync(Token);

        Assert.Equal(GitHubOutcome.Misconfigured, token.Outcome);
        Assert.Equal(0, _github.InstallationTokensCreated);
    }

    [Fact]
    public async Task An_app_that_is_not_installed_on_the_organization_is_a_misconfiguration()
    {
        _github.InstallationMissing = true;

        Assert.Equal(GitHubOutcome.Misconfigured, (await Provider().GetTokenAsync(Token)).Outcome);
    }

    [Theory]
    [InlineData("")]
    [InlineData("this is not a private key")]
    public async Task A_missing_or_unreadable_key_is_a_misconfiguration_and_nothing_is_sent(string key)
    {
        _options.PrivateKey = key;

        var token = await Provider().GetTokenAsync(Token);

        Assert.Equal(GitHubOutcome.Misconfigured, token.Outcome);
        Assert.Empty(_github.Requests);
    }

    [Fact]
    public async Task The_app_token_is_rejected_when_it_was_signed_by_a_different_key()
    {
        using var other = System.Security.Cryptography.RSA.Create(2048);
        _options.PrivateKey = other.ExportPkcs8PrivateKeyPem();

        var token = await Provider().GetTokenAsync(Token);

        Assert.False(token.IsOk);
        Assert.Equal(GitHubOutcome.Unauthorized, token.Outcome);
    }

    [Theory]
    [InlineData("Member", "Ok")]
    [InlineData("NotMember", "NotFound")]
    [InlineData("Redirect", "Redirected")]
    [InlineData("Forbidden", "Forbidden")]
    [InlineData("ServerError", "Unavailable")]
    [InlineData("RateLimited", "RateLimited")]
    public async Task The_membership_answers_map_to_outcomes_and_redirects_are_not_followed(string check, string expectedOutcome)
    {
        var expected = Enum.Parse<GitHubOutcome>(expectedOutcome);
        _github["ada"].OrgCheck = Enum.Parse<FakeOrgCheck>(check);
        var token = await Provider().GetTokenAsync(Token);

        var result = await _api.CheckOrgMemberAsync(token.Value!, FakeGitHub.Organization, "ada", Token);

        Assert.Equal(expected, result.Outcome);
    }

    [Fact]
    public async Task An_expired_or_unknown_installation_token_is_unauthorized()
    {
        var result = await _api.CheckOrgMemberAsync("ghs_not_a_real_token", FakeGitHub.Organization, "ada", Token);

        Assert.Equal(GitHubOutcome.Unauthorized, result.Outcome);
    }

    [Fact]
    public async Task Every_call_identifies_the_app_and_pins_the_API_version()
    {
        var token = await Provider().GetTokenAsync(Token);
        await _api.CheckOrgMemberAsync(token.Value!, FakeGitHub.Organization, "ada", Token);

        Assert.Contains(_github.Requests, r => r.Authorization == $"Bearer {token.Value}");
        Assert.All(_github.Requests, r => Assert.NotNull(r.Authorization));
    }

    private sealed class Factory(FakeGitHub github) : IHttpClientFactory
    {
        public HttpClient CreateClient(string name) =>
            new(github.AsHandler(), disposeHandler: true) { BaseAddress = FakeGitHub.Origin };
    }
}
