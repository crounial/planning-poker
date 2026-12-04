using System.Collections.Concurrent;
using Microsoft.Extensions.Options;
using PlanningPoker.Api.Hosting;

namespace PlanningPoker.Api.Rooms.GitHub;

/// <summary>
/// Protects the organization's shared GitHub rate limit: each person may start a limited number of issue fetches per
/// minute, and the automatic refresh on select tries a given story at most once a minute. In memory, like the other
/// limiters, which fits the single-instance deployment.
/// </summary>
internal sealed partial class GitHubFetchLimiter(TimeProvider clock, IOptions<SecurityOptions> options, ILogger<GitHubFetchLimiter> logger)
{
    private static readonly TimeSpan _window = TimeSpan.FromMinutes(1);
    private static readonly TimeSpan _hour = TimeSpan.FromHours(1);

    private readonly ConcurrentDictionary<Guid, Queue<DateTimeOffset>> _perUser = new();
    private readonly ConcurrentDictionary<Guid, DateTimeOffset> _autoAttempts = new();

    /// <summary>Null when the person may fetch now (and records it); otherwise how long to wait.</summary>
    public TimeSpan? TryAcquire(Guid userId)
    {
        var settings = options.Value.RateLimits;
        if (!settings.Enabled)
        {
            return null;
        }

        var now = clock.GetUtcNow();
        var queue = _perUser.GetOrAdd(userId, _ => new Queue<DateTimeOffset>());
        lock (queue)
        {
            // The queue holds the fetches of the last hour, oldest first.
            while (queue.Count > 0 && now - queue.Peek() >= _hour)
            {
                queue.Dequeue();
            }

            var perHour = Math.Max(1, settings.GitHubFetchesPerUserPerHour);
            if (queue.Count >= perHour)
            {
                LogLimited(logger, userId);
                return queue.Peek() + _hour - now;
            }

            var perMinute = Math.Max(1, settings.GitHubFetchesPerUserPerMinute);
            var lastMinute = queue.Count(at => now - at < _window);
            if (lastMinute >= perMinute)
            {
                LogLimited(logger, userId);
                return queue.First(at => now - at < _window) + _window - now;
            }

            queue.Enqueue(now);
            return null;
        }
    }

    /// <summary>
    /// What to tell a person who was limited: the short wait of the per-minute limit, or the longer one of the hourly
    /// limit. <paramref name="seconds"/> is how long until they may try again.
    /// </summary>
    public static string WaitAdvice(int? seconds) =>
        seconds is null or <= 90
            ? "that is a lot of GitHub lookups in a minute. Try again in a moment."
            : string.Create(
                System.Globalization.CultureInfo.InvariantCulture,
                $"you have used a lot of GitHub lookups this hour. Try again in about {(seconds.Value + 59) / 60} minutes.");

    /// <summary>True when nobody tried to refresh this story automatically within the last minute (and claims it).</summary>
    public bool TryClaimAutomaticRefresh(Guid storyId)
    {
        var now = clock.GetUtcNow();
        if (_autoAttempts.Count > 1024)
        {
            foreach (var (key, at) in _autoAttempts)
            {
                if (now - at >= _window)
                {
                    _autoAttempts.TryRemove(key, out _);
                }
            }
        }

        var claimed = false;
        _autoAttempts.AddOrUpdate(
            storyId,
            _ =>
            {
                claimed = true;
                return now;
            },
            (_, previous) =>
            {
                claimed = now - previous >= _window;
                return claimed ? now : previous;
            });
        return claimed;
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "GitHub fetch limit reached for user {UserId}")]
    private static partial void LogLimited(ILogger logger, Guid userId);
}
