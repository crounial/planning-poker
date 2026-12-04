namespace PlanningPoker.Api.Tests.Auth;

/// <summary>A clock tests move by hand. Timers still use the system clock; only "what time is it" is controlled.</summary>
internal sealed class ManualTimeProvider(DateTimeOffset start) : TimeProvider
{
    private DateTimeOffset _now = start;

    public override DateTimeOffset GetUtcNow() => _now;

    public void Advance(TimeSpan by) => _now += by;
}
