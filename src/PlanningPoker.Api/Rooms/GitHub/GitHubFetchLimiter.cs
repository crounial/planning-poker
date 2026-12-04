using System.Collections.Concurrent;
using Microsoft.Extensions.Options;
using PlanningPoker.Api.Hosting;

namespace PlanningPoker.Api.Rooms.GitHub;

/// <summary>
/// Protects the organization's shared GitHub rate limit: each person may start a limited number of issue fetches per
/// minute, and the automatic refresh on select tries a given story at most once a minute. In memory, like the other
/// limiters, which fits the single-instance deployment.
/// </summary>
internal sealed class GitHubFetchLimiter(TimeProvider clock, IOptions<SecurityOptions> options)
{
    private static readonly TimeSpan _window = TimeSpan.FromMinutes(1);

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
            while (queue.Count > 0 && now - queue.Peek() >= _window)
            {
                queue.Dequeue();
            }

            if (queue.Count >= Math.Max(1, settings.GitHubFetchesPerUserPerMinute))
            {
                return queue.Peek() + _window - now;
            }

            queue.Enqueue(now);
            return null;
        }
    }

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
}
