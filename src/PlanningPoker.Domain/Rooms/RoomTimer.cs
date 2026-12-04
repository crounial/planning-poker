namespace PlanningPoker.Domain.Rooms;

/// <summary>
/// Start, pause, resume, reset, and expire a room countdown. The API persists the result and broadcasts it;
/// clients render the remaining time from <see cref="RemainingSeconds"/>.
/// </summary>
public static class RoomTimer
{
    public const int MinSeconds = 1;
    public const int MaxSeconds = 3600;

    /// <summary>
    /// Starts a fresh countdown, or resumes a paused one (the remaining time wins over <paramref name="seconds"/>).
    /// Returns <see langword="false"/> when the timer is already running.
    /// </summary>
    public static bool Start(Room room, int seconds, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(room);
        ArgumentOutOfRangeException.ThrowIfLessThan(seconds, MinSeconds);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(seconds, MaxSeconds);

        ExpireIfDue(room, now);
        if (room.TimerStatus == TimerStatus.Running)
        {
            return false;
        }

        if (room.TimerStatus == TimerStatus.Paused)
        {
            return Resume(room, now);
        }

        room.TimerStatus = TimerStatus.Running;
        room.TimerDurationSeconds = seconds;
        room.TimerEndsAt = now.AddSeconds(seconds);
        room.TimerRemainingSeconds = null;
        return true;
    }

    /// <summary>Continues a paused countdown. No-op when the timer is not paused.</summary>
    public static bool Resume(Room room, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(room);
        if (room.TimerStatus != TimerStatus.Paused)
        {
            return false;
        }

        var remaining = Math.Max(0, room.TimerRemainingSeconds ?? 0);
        if (remaining == 0)
        {
            Expire(room, now);
            return true;
        }

        room.TimerStatus = TimerStatus.Running;
        room.TimerEndsAt = now.AddSeconds(remaining);
        room.TimerRemainingSeconds = null;
        return true;
    }

    /// <summary>Freezes a running countdown. No-op when it is not running (already due timers expire first).</summary>
    public static bool Pause(Room room, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(room);
        if (ExpireIfDue(room, now))
        {
            return true;
        }

        if (room.TimerStatus != TimerStatus.Running)
        {
            return false;
        }

        var remaining = RemainingSeconds(room, now);
        if (remaining == 0)
        {
            Expire(room, now);
            return true;
        }

        room.TimerStatus = TimerStatus.Paused;
        room.TimerRemainingSeconds = remaining;
        room.TimerEndsAt = null;
        return true;
    }

    /// <summary>Stops the countdown and restores the room's default duration. Returns whether anything changed.</summary>
    public static bool Reset(Room room)
    {
        ArgumentNullException.ThrowIfNull(room);
        if (room.TimerStatus == TimerStatus.Idle
            && room.TimerEndsAt is null
            && room.TimerRemainingSeconds is null
            && room.TimerDurationSeconds == room.TimerSecondsDefault)
        {
            return false;
        }

        Clear(room);
        return true;
    }

    /// <summary>Stops the countdown (used when the board moves: reveal, re-vote, or a new current story).</summary>
    public static void Clear(Room room)
    {
        ArgumentNullException.ThrowIfNull(room);
        room.TimerStatus = TimerStatus.Idle;
        room.TimerDurationSeconds = room.TimerSecondsDefault;
        room.TimerEndsAt = null;
        room.TimerRemainingSeconds = null;
    }

    /// <summary>Marks a running timer expired when its end is at or before <paramref name="now"/>.</summary>
    public static bool ExpireIfDue(Room room, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(room);
        if (room.TimerStatus == TimerStatus.Running
            && room.TimerEndsAt is DateTimeOffset ends
            && ends <= now)
        {
            Expire(room, now);
            return true;
        }

        return false;
    }

    public static void Expire(Room room, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(room);
        room.TimerStatus = TimerStatus.Expired;
        room.TimerRemainingSeconds = 0;
        room.TimerEndsAt = room.TimerEndsAt is { } ends && ends <= now ? ends : now;
    }

    public static int RemainingSeconds(Room room, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(room);
        return room.TimerStatus switch
        {
            TimerStatus.Running when room.TimerEndsAt is DateTimeOffset ends
                => Math.Max(0, (int)Math.Ceiling((ends - now).TotalSeconds)),
            TimerStatus.Paused => Math.Max(0, room.TimerRemainingSeconds ?? 0),
            TimerStatus.Expired => 0,
            _ => room.TimerDurationSeconds > 0 ? room.TimerDurationSeconds : room.TimerSecondsDefault,
        };
    }
}
