using Microsoft.Extensions.Options;

namespace PlanningPoker.Api.Hosting;

/// <summary>
/// Slows down guessing of room passphrases. Wrong guesses are counted per client and room, and per room across
/// all clients. Once a limit is reached, further attempts are refused (without running the password hash) until
/// the window that began with the first wrong guess ends. A correct passphrase clears that client's count.
/// </summary>
internal sealed class PassphraseGuard(IOptions<SecurityOptions> options, TimeProvider clock)
{
    private readonly object _gate = new();
    private readonly Dictionary<string, Counter> _perClient = [];
    private readonly Dictionary<string, Counter> _perRoom = [];
    private DateTimeOffset _nextSweep = DateTimeOffset.MinValue;

    private RateLimitSettings Settings => options.Value.RateLimits;

    /// <summary>How long the caller must wait, or null when an attempt is allowed.</summary>
    public TimeSpan? RetryAfter(string roomCode, string client)
    {
        if (!Settings.Enabled)
        {
            return null;
        }

        lock (_gate)
        {
            var now = clock.GetUtcNow();
            Sweep(now);
            var wait = Remaining(_perClient, ClientKey(roomCode, client), Settings.PassphraseFailuresPerClient, now);
            var roomWait = Remaining(_perRoom, Normalize(roomCode), Settings.PassphraseFailuresPerRoom, now);
            return Max(wait, roomWait);
        }
    }

    public void RecordFailure(string roomCode, string client)
    {
        if (!Settings.Enabled)
        {
            return;
        }

        lock (_gate)
        {
            var now = clock.GetUtcNow();
            Add(_perClient, ClientKey(roomCode, client), now);
            Add(_perRoom, Normalize(roomCode), now);
        }
    }

    public void RecordSuccess(string roomCode, string client)
    {
        lock (_gate)
        {
            _perClient.Remove(ClientKey(roomCode, client));
        }
    }

    private TimeSpan Window => TimeSpan.FromMinutes(Math.Max(1, Settings.PassphraseWindowMinutes));

    private TimeSpan? Remaining(Dictionary<string, Counter> counters, string key, int limit, DateTimeOffset now)
    {
        if (limit <= 0 || !counters.TryGetValue(key, out var counter))
        {
            return null;
        }

        var ends = counter.WindowStart + Window;
        if (now >= ends)
        {
            counters.Remove(key);
            return null;
        }

        return counter.Failures >= limit ? ends - now : null;
    }

    private void Add(Dictionary<string, Counter> counters, string key, DateTimeOffset now)
    {
        if (counters.TryGetValue(key, out var counter) && now < counter.WindowStart + Window)
        {
            counters[key] = counter with { Failures = counter.Failures + 1 };
        }
        else
        {
            counters[key] = new Counter(now, 1);
        }
    }

    private void Sweep(DateTimeOffset now)
    {
        if (now < _nextSweep)
        {
            return;
        }

        _nextSweep = now + TimeSpan.FromMinutes(1);
        var window = Window;
        foreach (var counters in new[] { _perClient, _perRoom })
        {
            var expired = counters.Where(p => now >= p.Value.WindowStart + window).Select(p => p.Key).ToList();
            foreach (var key in expired)
            {
                counters.Remove(key);
            }
        }
    }

    private static TimeSpan? Max(TimeSpan? a, TimeSpan? b) =>
        a is null ? b : b is null ? a : a > b ? a : b;

    private static string Normalize(string roomCode) => roomCode.Trim().ToUpperInvariant();

    private static string ClientKey(string roomCode, string client) => $"{Normalize(roomCode)}|{client}";

    private readonly record struct Counter(DateTimeOffset WindowStart, int Failures);
}
