using System.Net;
using System.Text.Json;
using System.Threading.Channels;
using Microsoft.AspNetCore.Http.Connections;
using Microsoft.AspNetCore.SignalR.Client;
using Microsoft.EntityFrameworkCore;
using PlanningPoker.Api.Realtime;
using PlanningPoker.Api.Rooms;
using PlanningPoker.Api.Tests.Persistence;
using PlanningPoker.Domain.Rooms;

namespace PlanningPoker.Api.Tests.Rooms;

[Collection(SqlServerCollectionDefinition.Name)]
public sealed class RoomHubTests(SqlServerFixture sql)
{
    private static readonly TimeSpan _wait = TimeSpan.FromSeconds(15);

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    // ------------------------------------------------------------- who may connect

    [Fact]
    public async Task Connecting_without_being_a_participant_of_the_room_is_refused_with_401()
    {
        await using var api = await ApiHarness.StartAsync(sql);
        using var client = api.CreateUser("Ada");
        var room = await ApiHarness.NewRoomAsync(client, cancellationToken: Token);
        using var stranger = api.CreateUser("Grace"); // signed in, but never joined
        using var signedOut = api.CreateSignedOutClient();
        var elsewhere = await ApiHarness.NewRoomAsync(stranger, cancellationToken: Token);

        foreach (var (code, user) in new (string, UserClient?)[]
        {
            (room.Code, null), // no cookie at all
            (room.Code, signedOut), // cookies, but no session
            (room.Code, stranger), // signed in, not in this room
            ("ZZZZZZ", client), // no such room
            (elsewhere.Code, client), // a room they are not in
        })
        {
            await using var connection = api.CreateHubConnection(code, user);
            var ex = await Assert.ThrowsAsync<HttpRequestException>(() => connection.StartAsync(Token));
            Assert.Equal(HttpStatusCode.Unauthorized, ex.StatusCode);
        }
    }

    [Fact]
    public async Task Nothing_secret_is_accepted_from_the_query_string()
    {
        await using var api = await ApiHarness.StartAsync(sql);
        using var client = api.CreateUser("Ada");
        var room = await ApiHarness.NewRoomAsync(client, cancellationToken: Token);
        using var anonymous = api.CreateSignedOutClient();
        var sessionCookie = client.CookieHeader.Split("; ").Single(c => c.StartsWith("pp_session=", StringComparison.Ordinal))["pp_session=".Length..];

        using var response = await anonymous.PostAsync(
            $"/hubs/room/negotiate?room={room.Code}&negotiateVersion=1&access_token={sessionCookie}", content: null, Token);

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Theory]
    [InlineData(HttpTransportType.LongPolling)]
    [InlineData(HttpTransportType.WebSockets)]
    public async Task A_participant_receives_a_snapshot_when_connecting(HttpTransportType transport)
    {
        await using var api = await ApiHarness.StartAsync(sql);
        using var client = api.CreateUser("Ada");
        var ada = await ApiHarness.NewRoomAsync(client, cancellationToken: Token);

        await using var connection = api.CreateHubConnection(ada.Code, ada, transport);
        using var events = new Events(connection);
        await connection.StartAsync(Token);

        var snapshot = await events.NextAsync<RoomSnapshot>("Snapshot");
        Assert.Equal(ada.Code, snapshot.Room.Code);
        Assert.Equal(ada.ParticipantId, snapshot.You.ParticipantId);
        var self = Assert.Single(snapshot.Participants);
        Assert.True(self.IsConnected);
    }

    // ------------------------------------------------------------------- presence

    [Fact]
    public async Task A_second_client_sees_a_participant_come_online_and_go_offline()
    {
        await using var api = await ApiHarness.StartAsync(sql);
        using var client = api.CreateUser("Ada");
        var ada = await ApiHarness.NewRoomAsync(client, cancellationToken: Token);
        var grace = await JoinAsync(api, ada.Code, "Grace");

        await using var adaConnection = api.CreateHubConnection(ada.Code, ada);
        using var adaEvents = new Events(adaConnection);
        await adaConnection.StartAsync(Token);
        await adaEvents.NextAsync<RoomSnapshot>("Snapshot");

        await using var graceConnection = api.CreateHubConnection(ada.Code, grace);
        await graceConnection.StartAsync(Token);
        var online = await adaEvents.NextAsync<PresenceChange>("PresenceChanged", c => c.ParticipantId == grace.ParticipantId);
        Assert.True(online.IsConnected);

        await graceConnection.StopAsync(Token);
        var offline = await adaEvents.NextAsync<PresenceChange>("PresenceChanged", c => c.ParticipantId == grace.ParticipantId);
        Assert.False(offline.IsConnected);
        Assert.True(offline.At >= online.At);

        await using var db = api.CreateDbContext();
        var row = await db.Participants.AsNoTracking().SingleAsync(p => p.Id == grace.ParticipantId, Token);
        Assert.False(row.IsConnected);
        Assert.NotNull(row.LeftAt);
    }

    [Fact]
    public async Task Presence_is_stored_on_the_participant_and_cleared_when_they_return()
    {
        await using var api = await ApiHarness.StartAsync(sql);
        using var client = api.CreateUser("Ada");
        var ada = await ApiHarness.NewRoomAsync(client, cancellationToken: Token);

        await using var connection = api.CreateHubConnection(ada.Code, ada);
        using var events = new Events(connection);
        await connection.StartAsync(Token);
        await events.NextAsync<RoomSnapshot>("Snapshot");

        await using (var db = api.CreateDbContext())
        {
            var row = await db.Participants.AsNoTracking().SingleAsync(p => p.Id == ada.ParticipantId, Token);
            Assert.True(row.IsConnected);
            Assert.Null(row.LeftAt);
        }

        await connection.StopAsync(Token);

        // The server finishes its disconnect work just after the client's stop returns, so poll briefly.
        var after = await ReadParticipantAsync();
        for (var attempt = 0; attempt < 50 && after.IsConnected; attempt++)
        {
            await Task.Delay(100, Token);
            after = await ReadParticipantAsync();
        }

        Assert.False(after.IsConnected);
        Assert.NotNull(after.LeftAt);

        async Task<Participant> ReadParticipantAsync()
        {
            await using var db2 = api.CreateDbContext();
            return await db2.Participants.AsNoTracking().SingleAsync(p => p.Id == ada.ParticipantId, Token);
        }
    }

    [Fact]
    public async Task A_second_tab_does_not_repeat_the_online_event_and_the_participant_stays_online_until_the_last_tab_closes()
    {
        await using var api = await ApiHarness.StartAsync(sql);
        using var client = api.CreateUser("Ada");
        var ada = await ApiHarness.NewRoomAsync(client, cancellationToken: Token);
        var grace = await JoinAsync(api, ada.Code, "Grace");

        await using var adaConnection = api.CreateHubConnection(ada.Code, ada);
        using var adaEvents = new Events(adaConnection);
        await adaConnection.StartAsync(Token);

        await using var tab1 = api.CreateHubConnection(ada.Code, grace);
        await tab1.StartAsync(Token);
        await adaEvents.NextAsync<PresenceChange>("PresenceChanged", c => c.ParticipantId == grace.ParticipantId && c.IsConnected);

        await using var tab2 = api.CreateHubConnection(ada.Code, grace);
        await tab2.StartAsync(Token);
        await tab1.StopAsync(Token);
        await adaEvents.ExpectNoneAsync("PresenceChanged", c => ((PresenceChange)c).ParticipantId == grace.ParticipantId);

        await tab2.StopAsync(Token);
        var offline = await adaEvents.NextAsync<PresenceChange>("PresenceChanged", c => c.ParticipantId == grace.ParticipantId);
        Assert.False(offline.IsConnected);
    }

    [Fact]
    public async Task Closing_a_tab_while_it_is_still_connecting_never_leaves_the_participant_online()
    {
        await using var api = await ApiHarness.StartAsync(sql);
        using var client = api.CreateUser("Ada");
        var ada = await ApiHarness.NewRoomAsync(client, cancellationToken: Token);

        // Start and stop straight away, so some stops land while the server is still running OnConnectedAsync.
        for (var i = 0; i < 12; i++)
        {
            await using var connection = api.CreateHubConnection(ada.Code, ada);
            await connection.StartAsync(Token);
            await connection.StopAsync(Token);
        }

        await using var db = api.CreateDbContext();
        var deadline = DateTimeOffset.UtcNow + _wait;
        var online = true;
        while (online && DateTimeOffset.UtcNow < deadline)
        {
            online = await db.Participants.AsNoTracking().Where(p => p.Id == ada.ParticipantId).Select(p => p.IsConnected).SingleAsync(Token);
            if (online)
            {
                await Task.Delay(100, Token);
            }
        }

        Assert.False(online);
    }

    // ----------------------------------------------------------------------- joins

    [Fact]
    public async Task A_new_joiner_is_pushed_to_the_room_but_not_to_other_rooms()
    {
        await using var api = await ApiHarness.StartAsync(sql);
        using var client = api.CreateUser("Ada");
        var ada = await ApiHarness.NewRoomAsync(client, cancellationToken: Token);
        var elsewhere = await ApiHarness.NewRoomAsync(client, cancellationToken: Token);

        await using var adaConnection = api.CreateHubConnection(ada.Code, ada);
        using var adaEvents = new Events(adaConnection);
        await adaConnection.StartAsync(Token);
        await using var otherConnection = api.CreateHubConnection(elsewhere.Code, elsewhere);
        using var otherEvents = new Events(otherConnection);
        await otherConnection.StartAsync(Token);

        var grace = await JoinAsync(api, ada.Code, "Grace", ParticipantRole.Observer);

        var joined = await adaEvents.NextAsync<ParticipantInfo>("ParticipantJoined");
        Assert.Equal(grace.ParticipantId, joined.Id);
        Assert.Equal("Grace", joined.DisplayName);
        Assert.Equal(ParticipantRole.Observer, joined.Role);
        Assert.False(joined.IsConnected);
        await otherEvents.ExpectNoneAsync("ParticipantJoined");
    }

    [Fact]
    public async Task A_rejected_join_pushes_nothing()
    {
        await using var api = await ApiHarness.StartAsync(sql);
        using var client = api.CreateUser("Ada");
        var ada = await ApiHarness.NewRoomAsync(client, cancellationToken: Token);
        await using var connection = api.CreateHubConnection(ada.Code, ada);
        using var events = new Events(connection);
        await connection.StartAsync(Token);

        // Rejoining as yourself resumes your seat: nobody new arrives, so nothing is pushed.
        using var resumed = await ApiHarness.JoinAsync(client, ada.Code, new { }, Token);

        Assert.Equal(HttpStatusCode.OK, resumed.StatusCode);
        await events.ExpectNoneAsync("ParticipantJoined");
    }

    [Fact]
    public async Task A_late_client_sees_everyone_who_joined_and_who_is_online_in_its_snapshot()
    {
        await using var api = await ApiHarness.StartAsync(sql);
        using var client = api.CreateUser("Ada");
        var ada = await ApiHarness.NewRoomAsync(client, cancellationToken: Token);
        var grace = await JoinAsync(api, ada.Code, "Grace");
        await using var adaConnection = api.CreateHubConnection(ada.Code, ada);
        await adaConnection.StartAsync(Token);

        await using var graceConnection = api.CreateHubConnection(ada.Code, grace);
        using var graceEvents = new Events(graceConnection);
        await graceConnection.StartAsync(Token);

        var snapshot = await graceEvents.NextAsync<RoomSnapshot>("Snapshot");
        Assert.Equal(grace.ParticipantId, snapshot.You.ParticipantId);
        Assert.Equal(["Ada", "Grace"], snapshot.Participants.Select(p => p.DisplayName));
        Assert.All(snapshot.Participants, p => Assert.True(p.IsConnected));
    }

    // ---------------------------------------------------------------------- voting

    [Fact]
    public async Task A_vote_is_pushed_to_the_room_as_who_voted_and_never_which_card()
    {
        await using var api = await ApiHarness.StartAsync(sql);
        using var client = api.CreateUser("Ada");
        var ada = await ApiHarness.NewRoomAsync(client, cancellationToken: Token);
        var grace = await JoinAsync(api, ada.Code, "Grace");
        await using var adaConnection = api.CreateHubConnection(ada.Code, ada);
        using var adaEvents = new Events(adaConnection);
        await adaConnection.StartAsync(Token);
        await adaEvents.NextAsync<RoomSnapshot>("Snapshot");

        using var graceClient = api.CreateClientFor(grace);
        using var response = await ApiHarness.VoteAsync(graceClient, ada.Code, "13", Token);
        response.EnsureSuccessStatusCode();

        var cast = await adaEvents.NextAsync<VoteCastEvent>("VoteCast");
        Assert.Equal(grace.ParticipantId, cast.ParticipantId);
        var raw = Assert.Single(adaEvents.Raw);
        using var json = JsonDocument.Parse(raw);
        var names = json.RootElement.EnumerateObject().Select(property => property.Name).Order().ToArray();
        // How long the card took is shared; which card it was never is.
        Assert.Equal(["participantId", "round", "storyId", "voteLatencySeconds"], names);
    }

    [Fact]
    public async Task The_reveal_is_pushed_to_everyone_in_the_room_with_every_card()
    {
        await using var api = await ApiHarness.StartAsync(sql);
        using var client = api.CreateUser("Ada");
        var ada = await ApiHarness.NewRoomAsync(client, cancellationToken: Token);
        var grace = await JoinAsync(api, ada.Code, "Grace");
        var elsewhere = await ApiHarness.NewRoomAsync(client, cancellationToken: Token);
        await using var graceConnection = api.CreateHubConnection(ada.Code, grace);
        using var graceEvents = new Events(graceConnection);
        await graceConnection.StartAsync(Token);
        await graceEvents.NextAsync<RoomSnapshot>("Snapshot");
        await using var otherConnection = api.CreateHubConnection(elsewhere.Code, elsewhere);
        using var otherEvents = new Events(otherConnection);
        await otherConnection.StartAsync(Token);
        using var adaClient = api.CreateClientFor(ada);
        using var graceClient = api.CreateClientFor(grace);
        (await ApiHarness.VoteAsync(adaClient, ada.Code, "5", Token)).EnsureSuccessStatusCode();
        (await ApiHarness.VoteAsync(graceClient, ada.Code, "8", Token)).EnsureSuccessStatusCode();

        (await ApiHarness.RevealAsync(adaClient, ada.Code, Token)).EnsureSuccessStatusCode();

        var revealed = await graceEvents.NextAsync<RevealedResult>("Revealed");
        Assert.Equal(
            [("Ada", "5"), ("Grace", "8")],
            revealed.Votes.Select(v => (v.DisplayName, v.Card)).OrderBy(v => v.DisplayName, StringComparer.Ordinal));
        Assert.Equal(6.5m, revealed.Stats.Average);
        await otherEvents.ExpectNoneAsync("Revealed");
    }

    [Fact]
    public async Task A_client_that_connects_mid_round_gets_who_has_voted_and_its_own_card_but_not_others()
    {
        await using var api = await ApiHarness.StartAsync(sql);
        using var client = api.CreateUser("Ada");
        var ada = await ApiHarness.NewRoomAsync(client, cancellationToken: Token);
        var grace = await JoinAsync(api, ada.Code, "Grace");
        using var adaClient = api.CreateClientFor(ada);
        using var graceClient = api.CreateClientFor(grace);
        (await ApiHarness.VoteAsync(adaClient, ada.Code, "5", Token)).EnsureSuccessStatusCode();
        (await ApiHarness.VoteAsync(graceClient, ada.Code, "8", Token)).EnsureSuccessStatusCode();

        await using var connection = api.CreateHubConnection(ada.Code, grace);
        using var events = new Events(connection);
        await connection.StartAsync(Token);
        var snapshot = await events.NextAsync<RoomSnapshot>("Snapshot");

        Assert.Equal("8", snapshot.You.Vote);
        Assert.All(snapshot.Participants, p => Assert.True(p.HasVoted));
        Assert.Null(snapshot.Result);
    }

    [Fact]
    public async Task A_client_that_connects_after_the_reveal_gets_the_result_in_its_snapshot()
    {
        await using var api = await ApiHarness.StartAsync(sql);
        using var client = api.CreateUser("Ada");
        var ada = await ApiHarness.NewRoomAsync(client, cancellationToken: Token);
        using var adaClient = api.CreateClientFor(ada);
        (await ApiHarness.VoteAsync(adaClient, ada.Code, "5", Token)).EnsureSuccessStatusCode();
        (await ApiHarness.RevealAsync(adaClient, ada.Code, Token)).EnsureSuccessStatusCode();

        await using var connection = api.CreateHubConnection(ada.Code, ada);
        using var events = new Events(connection);
        await connection.StartAsync(Token);
        var snapshot = await events.NextAsync<RoomSnapshot>("Snapshot");

        Assert.Equal([("Ada", "5")], snapshot.Result!.Votes.Select(v => (v.DisplayName, v.Card)));
        Assert.Equal(StoryStatus.Revealed, snapshot.Stories.Single().Status);
    }

    // --------------------------------------------------------------------- restart

    [Fact]
    public async Task Starting_the_api_clears_connected_flags_left_by_a_previous_process()
    {
        await using var first = await ApiHarness.StartAsync(sql);
        using var client = first.CreateUser("Ada");
        var ada = await ApiHarness.NewRoomAsync(client, cancellationToken: Token);
        await using (var db = first.CreateDbContext())
        {
            await db.Participants.Where(p => p.Id == ada.ParticipantId)
                .ExecuteUpdateAsync(s => s.SetProperty(p => p.IsConnected, true), Token);
        }

        await using var second = ApiHarness.StartOn(first.ConnectionString);
        using var secondClient = second.CreateClient(); // starts the host, which runs the reset

        await using var check = second.CreateDbContext();
        var row = await check.Participants.AsNoTracking().SingleAsync(p => p.Id == ada.ParticipantId, Token);
        Assert.False(row.IsConnected);
    }


    [Fact]
    public async Task A_revote_is_pushed_to_everyone_in_the_room_and_a_later_snapshot_is_a_fresh_round()
    {
        await using var api = await ApiHarness.StartAsync(sql);
        using var client = api.CreateUser("Ada");
        var ada = await ApiHarness.NewRoomAsync(client, cancellationToken: Token);
        var grace = await JoinAsync(api, ada.Code, "Grace");
        var elsewhere = await ApiHarness.NewRoomAsync(client, cancellationToken: Token);
        await using var graceConnection = api.CreateHubConnection(ada.Code, grace);
        using var graceEvents = new Events(graceConnection);
        await using var otherConnection = api.CreateHubConnection(elsewhere.Code, elsewhere);
        using var otherEvents = new Events(otherConnection);
        await graceConnection.StartAsync(Token);
        await otherConnection.StartAsync(Token);
        await graceEvents.NextAsync<RoomSnapshot>("Snapshot");
        await otherEvents.NextAsync<RoomSnapshot>("Snapshot");

        using var adaClient = api.CreateClientFor(ada);
        (await ApiHarness.VoteAsync(adaClient, ada.Code, "5", Token)).EnsureSuccessStatusCode();
        (await ApiHarness.RevealAsync(adaClient, ada.Code, Token)).EnsureSuccessStatusCode();
        await graceEvents.NextAsync<RevealedResult>("Revealed");

        using var response = await ApiHarness.RevoteAsync(adaClient, ada.Code, Token);
        response.EnsureSuccessStatusCode();
        var reset = await graceEvents.NextAsync<RoundReset>("RoundReset");
        Assert.Equal(2, reset.Round);
        await otherEvents.ExpectNoneAsync("RoundReset");

        await using var fresh = api.CreateHubConnection(ada.Code, grace);
        using var freshEvents = new Events(fresh);
        await fresh.StartAsync(Token);
        var snapshot = await freshEvents.NextAsync<RoomSnapshot>("Snapshot");
        Assert.Null(snapshot.Result);
        Assert.Null(snapshot.You.Vote);
        Assert.All(snapshot.Participants, p => Assert.False(p.HasVoted));
        Assert.Equal(StoryStatus.Voting, snapshot.Stories.Single().Status);
        Assert.Equal(2, snapshot.Stories.Single().CurrentRound);
    }

    [Fact]
    public async Task A_deck_change_is_pushed_to_the_room_with_the_new_cards()
    {
        await using var api = await ApiHarness.StartAsync(sql);
        using var client = api.CreateUser("Ada");
        var ada = await ApiHarness.NewRoomAsync(client, cancellationToken: Token);
        var grace = await JoinAsync(api, ada.Code, "Grace");
        await using var graceConnection = api.CreateHubConnection(ada.Code, grace);
        using var graceEvents = new Events(graceConnection);
        await graceConnection.StartAsync(Token);
        await graceEvents.NextAsync<RoomSnapshot>("Snapshot");

        using var adaClient = api.CreateClientFor(ada);
        (await ApiHarness.ChangeDeckAsync(adaClient, ada.Code, new { deckKind = "TShirt" }, Token))
            .EnsureSuccessStatusCode();

        var changed = await graceEvents.NextAsync<DeckChangedEvent>("DeckChanged");
        Assert.Equal(DeckKind.TShirt, changed.DeckKind);
        Assert.Equal(["XS", "S", "M", "L", "XL", "?", "\u2615"], changed.Cards);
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

    /// <summary>Collects every server push so a test can wait for one, or check that none arrived.</summary>
    private sealed class Events : IDisposable
    {
        private static readonly string[] _names = ["Snapshot", "ParticipantJoined", "PresenceChanged", "VoteCast", "Revealed", "RoundReset", "DeckChanged", "StoriesChanged", "TimerChanged", "TimerExpired", "RoomClosed"];

        private readonly Channel<(string Name, object Payload)> _channel = Channel.CreateUnbounded<(string, object)>();
        private readonly List<IDisposable> _subscriptions = [];

        /// <summary>The exact JSON of every VoteCast push, to check it carries no card.</summary>
        public List<string> Raw { get; } = [];

        public Events(HubConnection connection)
        {
            _subscriptions.Add(connection.On<RoomSnapshot>("Snapshot", p => Add("Snapshot", p)));
            _subscriptions.Add(connection.On<ParticipantInfo>("ParticipantJoined", p => Add("ParticipantJoined", p)));
            _subscriptions.Add(connection.On<PresenceChange>("PresenceChanged", p => Add("PresenceChanged", p)));
            _subscriptions.Add(connection.On<RevealedResult>("Revealed", p => Add("Revealed", p)));
            _subscriptions.Add(connection.On<RoundReset>("RoundReset", p => Add("RoundReset", p)));
            _subscriptions.Add(connection.On<DeckChangedEvent>("DeckChanged", p => Add("DeckChanged", p)));
            _subscriptions.Add(connection.On<StoriesChangedEvent>("StoriesChanged", p => Add("StoriesChanged", p)));
            _subscriptions.Add(connection.On<TimerChangedEvent>("TimerChanged", p => Add("TimerChanged", p)));
            _subscriptions.Add(connection.On<TimerChangedEvent>("TimerExpired", p => Add("TimerExpired", p)));
            _subscriptions.Add(connection.On<RoomClosedEvent>("RoomClosed", p => Add("RoomClosed", p)));
            _subscriptions.Add(connection.On<JsonElement>("VoteCast", p =>
            {
                // Keep the exact JSON as well as the typed event, so a test can check what is on the wire.
                Raw.Add(p.GetRawText());
                Add("VoteCast", p.Deserialize<VoteCastEvent>(ApiHarness.Json)!);
            }));
            Assert.NotEmpty(_names);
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

        public async Task ExpectNoneAsync(string name, Func<object, bool>? where = null)
        {
            // Give the server a moment to push anything it is going to; none of these arrive later than that.
            await Task.Delay(TimeSpan.FromMilliseconds(750), Token);
            while (_channel.Reader.TryRead(out var item))
            {
                Assert.False(item.Name == name && (where is null || where(item.Payload)), $"Unexpected {name} push.");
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
