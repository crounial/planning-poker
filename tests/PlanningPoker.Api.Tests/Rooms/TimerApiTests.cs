using System.Net;
using System.Text.Json;
using Microsoft.AspNetCore.SignalR.Client;
using Microsoft.EntityFrameworkCore;
using PlanningPoker.Api.Rooms;
using PlanningPoker.Api.Tests.Persistence;
using PlanningPoker.Domain.Rooms;

namespace PlanningPoker.Api.Tests.Rooms;

[Collection(SqlServerCollectionDefinition.Name)]
public sealed class TimerApiTests(SqlServerFixture sql)
{
    private static readonly TimeSpan _wait = TimeSpan.FromSeconds(15);

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_new_room_has_an_idle_timer()
    {
        var (api, ada, _, _) = await OpenAsync();
        await using var _ = api;

        var snapshot = await SnapshotAsync(api, ada);
        Assert.Equal(TimerStatus.Idle, snapshot.Timer.Status);
        Assert.Equal(0, snapshot.Timer.DurationSeconds);
        Assert.Equal(0, snapshot.Timer.RemainingSeconds);
        Assert.Null(snapshot.Timer.EndsAt);
    }

    [Fact]
    public async Task The_facilitator_can_start_pause_resume_and_reset_the_timer()
    {
        var (api, ada, grace, _) = await OpenAsync();
        await using var _ = api;
        using var facilitator = api.CreateClientFor(ada);

        using var started = await ApiHarness.StartTimerAsync(facilitator, ada.Code, new { seconds = 30 }, Token);
        Assert.Equal(HttpStatusCode.OK, started.StatusCode);
        Assert.Contains("no-store", started.Headers.CacheControl?.ToString(), StringComparison.Ordinal);
        var start = await ApiHarness.ReadAsync<TimerChangedEvent>(started, Token);
        Assert.Equal(TimerStatus.Running, start.Timer.Status);
        Assert.Equal(30, start.Timer.DurationSeconds);
        Assert.InRange(start.Timer.RemainingSeconds, 29, 30);
        Assert.NotNull(start.Timer.EndsAt);

        var running = await SnapshotAsync(api, grace);
        Assert.Equal(TimerStatus.Running, running.Timer.Status);
        Assert.Equal(start.Timer.EndsAt, running.Timer.EndsAt);

        using var paused = await ApiHarness.PauseTimerAsync(facilitator, ada.Code, Token);
        paused.EnsureSuccessStatusCode();
        var pause = await ApiHarness.ReadAsync<TimerChangedEvent>(paused, Token);
        Assert.Equal(TimerStatus.Paused, pause.Timer.Status);
        Assert.InRange(pause.Timer.RemainingSeconds, 28, 30);
        Assert.Null(pause.Timer.EndsAt);
        var remaining = pause.Timer.RemainingSeconds;

        var mid = await SnapshotAsync(api, grace);
        Assert.Equal(TimerStatus.Paused, mid.Timer.Status);
        Assert.Equal(remaining, mid.Timer.RemainingSeconds);

        using var resumed = await ApiHarness.StartTimerAsync(facilitator, ada.Code, new { }, Token);
        resumed.EnsureSuccessStatusCode();
        var resume = await ApiHarness.ReadAsync<TimerChangedEvent>(resumed, Token);
        Assert.Equal(TimerStatus.Running, resume.Timer.Status);
        Assert.InRange(resume.Timer.RemainingSeconds, remaining - 1, remaining);
        Assert.NotNull(resume.Timer.EndsAt);

        using var reset = await ApiHarness.ResetTimerAsync(facilitator, ada.Code, Token);
        reset.EnsureSuccessStatusCode();
        var idle = await ApiHarness.ReadAsync<TimerChangedEvent>(reset, Token);
        Assert.Equal(TimerStatus.Idle, idle.Timer.Status);
        Assert.Equal(0, idle.Timer.DurationSeconds);
        Assert.Null(idle.Timer.EndsAt);
        Assert.Equal(TimerStatus.Idle, (await SnapshotAsync(api, grace)).Timer.Status);
    }

    [Fact]
    public async Task Start_uses_the_room_default_when_seconds_are_omitted()
    {
        await using var api = await ApiHarness.StartAsync(sql);
        using var anon = api.CreateUser("Ada");
        var ada = await ApiHarness.NewRoomAsync(
            anon, new { name = "Sprint planning", timerSecondsDefault = 45 }, Token);
        using var facilitator = api.CreateClientFor(ada);

        using var started = await ApiHarness.StartTimerAsync(facilitator, ada.Code, new { }, Token);
        started.EnsureSuccessStatusCode();
        var change = await ApiHarness.ReadAsync<TimerChangedEvent>(started, Token);
        Assert.Equal(45, change.Timer.DurationSeconds);
        Assert.InRange(change.Timer.RemainingSeconds, 44, 45);
    }

    [Fact]
    public async Task Start_requires_seconds_when_the_room_has_no_default_and_rejects_out_of_range_values()
    {
        var (api, ada, _, _) = await OpenAsync();
        await using var _ = api;
        using var facilitator = api.CreateClientFor(ada);

        using var missing = await ApiHarness.StartTimerAsync(facilitator, ada.Code, new { }, Token);
        using var zero = await ApiHarness.StartTimerAsync(facilitator, ada.Code, new { seconds = 0 }, Token);
        using var high = await ApiHarness.StartTimerAsync(facilitator, ada.Code, new { seconds = 3601 }, Token);

        Assert.Equal(HttpStatusCode.BadRequest, missing.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, zero.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, high.StatusCode);
    }

    [Fact]
    public async Task A_voter_or_observer_cannot_control_the_timer_and_a_closed_room_refuses_changes()
    {
        var (api, ada, grace, linus) = await OpenAsync();
        await using var _ = api;
        using var facilitator = api.CreateClientFor(ada);
        using var voter = api.CreateClientFor(grace);
        using var observer = api.CreateClientFor(linus);

        using var voterStart = await ApiHarness.StartTimerAsync(voter, ada.Code, new { seconds = 30 }, Token);
        using var observerStart = await ApiHarness.StartTimerAsync(observer, ada.Code, new { seconds = 30 }, Token);
        Assert.Equal(HttpStatusCode.Forbidden, voterStart.StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, observerStart.StatusCode);

        (await ApiHarness.StartTimerAsync(facilitator, ada.Code, new { seconds = 30 }, Token)).EnsureSuccessStatusCode();
        using var voterPause = await ApiHarness.PauseTimerAsync(voter, ada.Code, Token);
        using var observerReset = await ApiHarness.ResetTimerAsync(observer, ada.Code, Token);
        Assert.Equal(HttpStatusCode.Forbidden, voterPause.StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, observerReset.StatusCode);

        using var idlePause = await ApiHarness.PauseTimerAsync(facilitator, ada.Code, Token);
        idlePause.EnsureSuccessStatusCode();
        (await ApiHarness.ResetTimerAsync(facilitator, ada.Code, Token)).EnsureSuccessStatusCode();
        using var pauseIdle = await ApiHarness.PauseTimerAsync(facilitator, ada.Code, Token);
        Assert.Equal(HttpStatusCode.Conflict, pauseIdle.StatusCode);

        await api.CloseRoomAsync(ada.Code, Token);
        using var closed = await ApiHarness.StartTimerAsync(facilitator, ada.Code, new { seconds = 30 }, Token);
        Assert.Equal(HttpStatusCode.Conflict, closed.StatusCode);
    }

    [Fact]
    public async Task Timer_commands_need_a_participant_token()
    {
        var (api, ada, _, _) = await OpenAsync();
        await using var _ = api;
        using var client = api.CreateSignedOutClient();
        using var signedIn = api.CreateUser("Grace");

        using var start = await ApiHarness.StartTimerAsync(client, ada.Code, new { seconds = 30 }, Token);
        using var missing = await ApiHarness.StartTimerAsync(signedIn, "ZZZZZZ", new { seconds = 30 }, Token);
        Assert.Equal(HttpStatusCode.Unauthorized, start.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, missing.StatusCode);
    }

    [Fact]
    public async Task Starting_the_timer_is_pushed_to_everyone_in_the_room()
    {
        var (api, ada, grace, linus) = await OpenAsync();
        await using var _ = api;
        await using var graceHub = api.CreateHubConnection(ada.Code, grace);
        await using var linusHub = api.CreateHubConnection(linus.Code, linus);
        using var graceEvents = new HubEvents(graceHub);
        using var linusEvents = new HubEvents(linusHub);
        await graceHub.StartAsync(Token);
        await linusHub.StartAsync(Token);
        await graceEvents.NextAsync<RoomSnapshot>("Snapshot");
        await linusEvents.NextAsync<RoomSnapshot>("Snapshot");

        using var facilitator = api.CreateClientFor(ada);
        (await ApiHarness.StartTimerAsync(facilitator, ada.Code, new { seconds = 20 }, Token)).EnsureSuccessStatusCode();

        var started = await graceEvents.NextAsync<TimerChangedEvent>("TimerChanged");
        Assert.Equal(TimerStatus.Running, started.Timer.Status);
        Assert.Equal(20, started.Timer.DurationSeconds);
        var also = await linusEvents.NextAsync<TimerChangedEvent>("TimerChanged");
        Assert.Equal(started.Timer.EndsAt, also.Timer.EndsAt);

        (await ApiHarness.PauseTimerAsync(facilitator, ada.Code, Token)).EnsureSuccessStatusCode();
        var paused = await graceEvents.NextAsync<TimerChangedEvent>("TimerChanged");
        Assert.Equal(TimerStatus.Paused, paused.Timer.Status);
    }

    [Fact]
    public async Task Expiry_is_pushed_and_does_not_reveal_the_cards()
    {
        var (api, ada, grace, _) = await OpenAsync();
        await using var _ = api;
        await using var graceHub = api.CreateHubConnection(ada.Code, grace);
        using var events = new HubEvents(graceHub);
        await graceHub.StartAsync(Token);
        await events.NextAsync<RoomSnapshot>("Snapshot");

        using var facilitator = api.CreateClientFor(ada);
        using var voter = api.CreateClientFor(grace);
        (await ApiHarness.VoteAsync(facilitator, ada.Code, "5", Token)).EnsureSuccessStatusCode();
        (await ApiHarness.StartTimerAsync(facilitator, ada.Code, new { seconds = 1 }, Token)).EnsureSuccessStatusCode();

        var expired = await events.NextAsync<TimerChangedEvent>("TimerExpired");
        Assert.Equal(TimerStatus.Expired, expired.Timer.Status);
        Assert.Equal(0, expired.Timer.RemainingSeconds);

        var snapshot = await SnapshotAsync(api, grace);
        Assert.Equal(TimerStatus.Expired, snapshot.Timer.Status);
        Assert.Null(snapshot.Result);
        Assert.Equal(StoryStatus.Voting, snapshot.Stories[0].Status);
        Assert.True(snapshot.Participants.First(p => p.Id == ada.ParticipantId).HasVoted);

        (await ApiHarness.VoteAsync(voter, ada.Code, "8", Token)).EnsureSuccessStatusCode();
        (await ApiHarness.RevealAsync(facilitator, ada.Code, Token)).EnsureSuccessStatusCode();
        var revealed = await SnapshotAsync(api, grace);
        Assert.NotNull(revealed.Result);
        Assert.Equal(TimerStatus.Idle, revealed.Timer.Status);
    }

    [Fact]
    public async Task A_paused_timer_does_not_expire_after_its_original_end()
    {
        var (api, ada, grace, _) = await OpenAsync();
        await using var _ = api;
        await using var graceHub = api.CreateHubConnection(ada.Code, grace);
        using var events = new HubEvents(graceHub);
        await graceHub.StartAsync(Token);
        await events.NextAsync<RoomSnapshot>("Snapshot");

        using var facilitator = api.CreateClientFor(ada);
        (await ApiHarness.StartTimerAsync(facilitator, ada.Code, new { seconds = 3 }, Token)).EnsureSuccessStatusCode();
        (await ApiHarness.PauseTimerAsync(facilitator, ada.Code, Token)).EnsureSuccessStatusCode();
        await events.NextAsync<TimerChangedEvent>("TimerChanged", c => c.Timer.Status == TimerStatus.Paused);

        await Task.Delay(TimeSpan.FromSeconds(4), Token);
        await events.ExpectNoneAsync("TimerExpired");
        var snapshot = await SnapshotAsync(api, grace);
        Assert.Equal(TimerStatus.Paused, snapshot.Timer.Status);
        Assert.True(snapshot.Timer.RemainingSeconds >= 0);
    }

    [Fact]
    public async Task Revealing_or_starting_a_re_vote_clears_a_running_timer()
    {
        var (api, ada, grace, _) = await OpenAsync();
        await using var _ = api;
        using var facilitator = api.CreateClientFor(ada);
        using var voter = api.CreateClientFor(grace);

        (await ApiHarness.StartTimerAsync(facilitator, ada.Code, new { seconds = 60 }, Token)).EnsureSuccessStatusCode();
        (await ApiHarness.VoteAsync(facilitator, ada.Code, "5", Token)).EnsureSuccessStatusCode();
        (await ApiHarness.VoteAsync(voter, ada.Code, "8", Token)).EnsureSuccessStatusCode();
        (await ApiHarness.RevealAsync(facilitator, ada.Code, Token)).EnsureSuccessStatusCode();

        var revealed = await SnapshotAsync(api, ada);
        Assert.NotNull(revealed.Result);
        Assert.Equal(TimerStatus.Idle, revealed.Timer.Status);

        (await ApiHarness.StartTimerAsync(facilitator, ada.Code, new { seconds = 60 }, Token)).EnsureSuccessStatusCode();
        (await ApiHarness.RevoteAsync(facilitator, ada.Code, Token)).EnsureSuccessStatusCode();
        var after = await SnapshotAsync(api, grace);
        Assert.Equal((StoryStatus.Voting, 2), (after.Stories[0].Status, after.Stories[0].CurrentRound));
        Assert.Equal(TimerStatus.Idle, after.Timer.Status);

        await using var db = api.CreateDbContext();
        Assert.Equal(2, await db.Votes.CountAsync(v => v.Round == 1, Token));
        Assert.Equal(0, await db.Votes.CountAsync(v => v.Round == 2, Token));
    }

    private async Task<(
        ApiHarness Api,
        ParticipantSessionResponse Ada,
        ParticipantSessionResponse Grace,
        ParticipantSessionResponse Linus)> OpenAsync()
    {
        var api = await ApiHarness.StartAsync(sql);
        using var client = api.CreateUser("Ada");
        var ada = await ApiHarness.NewRoomAsync(client, cancellationToken: Token);
        var grace = await JoinAsync(api, ada.Code, "Grace");
        var linus = await JoinAsync(api, ada.Code, "Linus", ParticipantRole.Observer);
        return (api, ada, grace, linus);
    }

    private static async Task<ParticipantSessionResponse> JoinAsync(
        ApiHarness api,
        string code,
        string name,
        ParticipantRole role = ParticipantRole.Voter)
    {
        using var client = api.CreateUser(name);
        using var response = await ApiHarness.JoinAsync(client, code, new { displayName = name, role }, Token);
        response.EnsureSuccessStatusCode();
        return await ApiHarness.ReadAsync<ParticipantSessionResponse>(response, Token);
    }

    private static async Task<RoomSnapshot> SnapshotAsync(ApiHarness api, ParticipantSessionResponse who)
    {
        using var client = api.CreateClientFor(who);
        using var response = await client.GetAsync($"/api/rooms/{who.Code}", Token);
        response.EnsureSuccessStatusCode();
        return JsonSerializer.Deserialize<RoomSnapshot>(
            await response.Content.ReadAsStringAsync(Token), ApiHarness.Json)!;
    }

    /// <summary>Subscribes to the timer hub events (and the snapshot sent on connect).</summary>
    private sealed class HubEvents : IDisposable
    {
        private readonly System.Threading.Channels.Channel<(string Name, object Payload)> _channel =
            System.Threading.Channels.Channel.CreateUnbounded<(string, object)>();
        private readonly List<IDisposable> _subscriptions = [];

        public HubEvents(Microsoft.AspNetCore.SignalR.Client.HubConnection connection)
        {
            _subscriptions.Add(connection.On<RoomSnapshot>("Snapshot", p => Add("Snapshot", p)));
            _subscriptions.Add(connection.On<TimerChangedEvent>("TimerChanged", p => Add("TimerChanged", p)));
            _subscriptions.Add(connection.On<TimerChangedEvent>("TimerExpired", p => Add("TimerExpired", p)));
        }

        public async Task<T> NextAsync<T>(string name, Func<T, bool>? where = null)
            where T : class
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(Token);
            timeout.CancelAfter(_wait);
            while (true)
            {
                var item = await _channel.Reader.ReadAsync(timeout.Token);
                if (item.Name == name && item.Payload is T payload && (where is null || where(payload)))
                {
                    return payload;
                }
            }
        }

        public async Task ExpectNoneAsync(string name)
        {
            await Task.Delay(TimeSpan.FromMilliseconds(750), Token);
            while (_channel.Reader.TryRead(out var item))
            {
                Assert.False(item.Name == name, $"Unexpected {name} push.");
            }
        }

        public void Dispose()
        {
            foreach (var subscription in _subscriptions)
            {
                subscription.Dispose();
            }
        }

        private void Add(string name, object payload) => _channel.Writer.TryWrite((name, payload));
    }
}
