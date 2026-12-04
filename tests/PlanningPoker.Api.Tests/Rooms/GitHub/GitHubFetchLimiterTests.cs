using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using PlanningPoker.Api.Hosting;
using PlanningPoker.Api.Rooms.GitHub;
using PlanningPoker.Api.Tests.Auth;

namespace PlanningPoker.Api.Tests.Rooms.GitHub;

/// <summary>The per-person limits that protect the organization's shared GitHub budget (plan section 9, item 11).</summary>
public sealed class GitHubFetchLimiterTests
{
    private readonly ManualTimeProvider _clock = new(new DateTimeOffset(2026, 12, 4, 12, 0, 0, TimeSpan.Zero));

    private GitHubFetchLimiter Limiter(int perMinute, int perHour)
    {
        var options = new SecurityOptions();
        options.RateLimits.GitHubFetchesPerUserPerMinute = perMinute;
        options.RateLimits.GitHubFetchesPerUserPerHour = perHour;
        return new GitHubFetchLimiter(_clock, Options.Create(options), NullLogger<GitHubFetchLimiter>.Instance);
    }

    [Fact]
    public void The_minute_limit_waits_until_the_oldest_fetch_leaves_the_minute()
    {
        var limiter = Limiter(perMinute: 3, perHour: 100);
        var user = Guid.NewGuid();
        for (var i = 0; i < 3; i++)
        {
            Assert.Null(limiter.TryAcquire(user));
            _clock.Advance(TimeSpan.FromSeconds(10));
        }

        var wait = limiter.TryAcquire(user);

        Assert.Equal(TimeSpan.FromSeconds(30), wait);
        _clock.Advance(TimeSpan.FromSeconds(31));
        Assert.Null(limiter.TryAcquire(user));
    }

    [Fact]
    public void The_hour_limit_stops_a_steady_stream_that_the_minute_limit_alone_would_allow()
    {
        var limiter = Limiter(perMinute: 3, perHour: 5);
        var user = Guid.NewGuid();
        var first = _clock.GetUtcNow();
        for (var i = 0; i < 5; i++)
        {
            Assert.Null(limiter.TryAcquire(user));
            _clock.Advance(TimeSpan.FromMinutes(2));
        }

        var wait = limiter.TryAcquire(user);

        // The oldest of the five counts until an hour after it was made.
        Assert.Equal(first + TimeSpan.FromHours(1) - _clock.GetUtcNow(), wait);
        Assert.True(wait > TimeSpan.FromMinutes(45));
        _clock.Advance(wait!.Value + TimeSpan.FromSeconds(1));
        Assert.Null(limiter.TryAcquire(user));
    }

    [Fact]
    public void People_have_their_own_budgets()
    {
        var limiter = Limiter(perMinute: 1, perHour: 1);

        Assert.Null(limiter.TryAcquire(Guid.NewGuid()));
        Assert.Null(limiter.TryAcquire(Guid.NewGuid()));
    }

    [Theory]
    [InlineData(null, "in a minute")]
    [InlineData(30, "in a minute")]
    [InlineData(90, "in a minute")]
    [InlineData(91, "this hour")]
    [InlineData(2400, "about 40 minutes")]
    public void The_advice_names_the_limit_that_was_hit(int? seconds, string expected)
    {
        Assert.Contains(expected, GitHubFetchLimiter.WaitAdvice(seconds), StringComparison.Ordinal);
    }
}
