using Microsoft.Extensions.Options;
using PlanningPoker.Api.Hosting;

namespace PlanningPoker.Api.Tests.Hosting;

public sealed class PassphraseGuardTests
{
    private readonly ManualClock _clock = new();

    private PassphraseGuard Guard(Action<RateLimitSettings>? tune = null)
    {
        var options = new SecurityOptions();
        options.RateLimits.PassphraseFailuresPerClient = 3;
        options.RateLimits.PassphraseFailuresPerRoom = 5;
        options.RateLimits.PassphraseWindowMinutes = 10;
        tune?.Invoke(options.RateLimits);
        return new PassphraseGuard(Options.Create(options), _clock);
    }

    [Fact]
    public void A_client_is_locked_out_after_too_many_wrong_guesses_until_the_window_ends()
    {
        var guard = Guard();
        for (var i = 0; i < 3; i++)
        {
            Assert.Null(guard.RetryAfter("ABC234", "1.1.1.1"));
            guard.RecordFailure("ABC234", "1.1.1.1");
        }

        Assert.Equal(TimeSpan.FromMinutes(10), guard.RetryAfter("ABC234", "1.1.1.1"));
        _clock.Advance(TimeSpan.FromMinutes(4));
        Assert.Equal(TimeSpan.FromMinutes(6), guard.RetryAfter("abc234 ", "1.1.1.1"));
        _clock.Advance(TimeSpan.FromMinutes(6));
        Assert.Null(guard.RetryAfter("ABC234", "1.1.1.1"));
    }

    [Fact]
    public void Another_client_or_another_room_is_not_affected_by_one_clients_lockout()
    {
        var guard = Guard();
        for (var i = 0; i < 3; i++)
        {
            guard.RecordFailure("ABC234", "1.1.1.1");
        }

        Assert.Null(guard.RetryAfter("ABC234", "2.2.2.2"));
        Assert.Null(guard.RetryAfter("ZZZ999", "1.1.1.1"));
    }

    [Fact]
    public void Guesses_from_many_clients_lock_the_room_for_everyone()
    {
        var guard = Guard();
        for (var i = 0; i < 5; i++)
        {
            guard.RecordFailure("ABC234", $"10.0.0.{i}");
        }

        Assert.NotNull(guard.RetryAfter("ABC234", "10.9.9.9"));
        Assert.Null(guard.RetryAfter("OTHER2", "10.9.9.9"));
    }

    [Fact]
    public void A_correct_passphrase_clears_that_clients_count()
    {
        var guard = Guard();
        guard.RecordFailure("ABC234", "1.1.1.1");
        guard.RecordFailure("ABC234", "1.1.1.1");
        guard.RecordSuccess("ABC234", "1.1.1.1");
        guard.RecordFailure("ABC234", "1.1.1.1");
        guard.RecordFailure("ABC234", "1.1.1.1");

        Assert.Null(guard.RetryAfter("ABC234", "1.1.1.1"));
    }

    [Fact]
    public void Counts_restart_after_the_window_and_the_guard_can_be_switched_off()
    {
        var guard = Guard();
        guard.RecordFailure("ABC234", "1.1.1.1");
        guard.RecordFailure("ABC234", "1.1.1.1");
        _clock.Advance(TimeSpan.FromMinutes(11));
        guard.RecordFailure("ABC234", "1.1.1.1");
        Assert.Null(guard.RetryAfter("ABC234", "1.1.1.1"));

        var off = Guard(s => s.Enabled = false);
        for (var i = 0; i < 50; i++)
        {
            off.RecordFailure("ABC234", "1.1.1.1");
        }

        Assert.Null(off.RetryAfter("ABC234", "1.1.1.1"));
    }

    private sealed class ManualClock : TimeProvider
    {
        private DateTimeOffset _now = new(2026, 12, 4, 6, 0, 0, TimeSpan.Zero);

        public override DateTimeOffset GetUtcNow() => _now;

        public void Advance(TimeSpan by) => _now += by;
    }
}
