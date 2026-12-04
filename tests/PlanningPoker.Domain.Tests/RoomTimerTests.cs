using PlanningPoker.Domain.Rooms;

namespace PlanningPoker.Domain.Tests;

public sealed class RoomTimerTests
{
    private static readonly DateTimeOffset _now = new(2026, 12, 4, 5, 0, 0, TimeSpan.Zero);

    private static Room Room(int defaultSeconds = 60) => new() { TimerSecondsDefault = defaultSeconds };

    [Fact]
    public void Start_runs_for_the_given_seconds()
    {
        var room = Room();

        Assert.True(RoomTimer.Start(room, 30, _now));

        Assert.Equal(TimerStatus.Running, room.TimerStatus);
        Assert.Equal(30, room.TimerDurationSeconds);
        Assert.Equal(_now.AddSeconds(30), room.TimerEndsAt);
        Assert.Null(room.TimerRemainingSeconds);
        Assert.Equal(30, RoomTimer.RemainingSeconds(room, _now));
        Assert.Equal(29, RoomTimer.RemainingSeconds(room, _now.AddMilliseconds(1001)));
    }

    [Fact]
    public void Start_is_refused_while_the_timer_is_already_running()
    {
        var room = Room();
        Assert.True(RoomTimer.Start(room, 30, _now));
        var ends = room.TimerEndsAt;

        Assert.False(RoomTimer.Start(room, 10, _now.AddSeconds(1)));
        Assert.Equal(30, room.TimerDurationSeconds);
        Assert.Equal(ends, room.TimerEndsAt);
    }

    [Fact]
    public void Pause_freezes_the_remaining_time_and_start_resumes_it()
    {
        var room = Room();
        RoomTimer.Start(room, 30, _now);

        Assert.True(RoomTimer.Pause(room, _now.AddSeconds(10)));
        Assert.Equal(TimerStatus.Paused, room.TimerStatus);
        Assert.Equal(20, room.TimerRemainingSeconds);
        Assert.Null(room.TimerEndsAt);
        Assert.Equal(20, RoomTimer.RemainingSeconds(room, _now.AddSeconds(100)));

        Assert.True(RoomTimer.Start(room, 99, _now.AddSeconds(100)));
        Assert.Equal(TimerStatus.Running, room.TimerStatus);
        Assert.Equal(_now.AddSeconds(120), room.TimerEndsAt);
        Assert.Null(room.TimerRemainingSeconds);
        Assert.Equal(20, RoomTimer.RemainingSeconds(room, _now.AddSeconds(100)));
    }

    [Fact]
    public void Pause_is_a_no_op_when_the_timer_is_not_running()
    {
        var room = Room();
        Assert.False(RoomTimer.Pause(room, _now));
        RoomTimer.Start(room, 15, _now);
        RoomTimer.Pause(room, _now.AddSeconds(5));
        Assert.False(RoomTimer.Pause(room, _now.AddSeconds(6)));
        Assert.Equal(10, room.TimerRemainingSeconds);
    }

    [Fact]
    public void Reset_returns_to_idle_with_the_room_default()
    {
        var room = Room(45);
        RoomTimer.Start(room, 30, _now);
        RoomTimer.Pause(room, _now.AddSeconds(5));

        Assert.True(RoomTimer.Reset(room));
        Assert.Equal(TimerStatus.Idle, room.TimerStatus);
        Assert.Equal(45, room.TimerDurationSeconds);
        Assert.Null(room.TimerEndsAt);
        Assert.Null(room.TimerRemainingSeconds);
        Assert.False(RoomTimer.Reset(room));
    }

    [Fact]
    public void ExpireIfDue_marks_a_finished_countdown_and_does_not_change_an_early_one()
    {
        var room = Room();
        RoomTimer.Start(room, 10, _now);

        Assert.False(RoomTimer.ExpireIfDue(room, _now.AddSeconds(9)));
        Assert.Equal(TimerStatus.Running, room.TimerStatus);

        Assert.True(RoomTimer.ExpireIfDue(room, _now.AddSeconds(10)));
        Assert.Equal(TimerStatus.Expired, room.TimerStatus);
        Assert.Equal(0, room.TimerRemainingSeconds);
        Assert.Equal(_now.AddSeconds(10), room.TimerEndsAt);
        Assert.Equal(0, RoomTimer.RemainingSeconds(room, _now.AddSeconds(20)));
    }

    [Fact]
    public void Pause_expires_a_timer_that_has_already_run_out()
    {
        var room = Room();
        RoomTimer.Start(room, 10, _now);

        Assert.True(RoomTimer.Pause(room, _now.AddSeconds(10)));
        Assert.Equal(TimerStatus.Expired, room.TimerStatus);
    }

    [Fact]
    public void Clear_stops_the_countdown_so_a_reveal_or_new_story_does_not_leave_it_running()
    {
        var room = Room(60);
        RoomTimer.Start(room, 20, _now);
        RoomTimer.Clear(room);

        Assert.Equal(TimerStatus.Idle, room.TimerStatus);
        Assert.Equal(60, room.TimerDurationSeconds);
        Assert.Null(room.TimerEndsAt);
    }
}
