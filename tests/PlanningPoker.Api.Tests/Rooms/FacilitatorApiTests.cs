using System.Net;
using System.Net.Http.Json;
using System.Threading.Channels;
using Microsoft.AspNetCore.SignalR.Client;
using Microsoft.EntityFrameworkCore;
using PlanningPoker.Api.Rooms;
using PlanningPoker.Api.Tests.Persistence;
using PlanningPoker.Domain.Rooms;

namespace PlanningPoker.Api.Tests.Rooms;

/// <summary>The facilitator can be anyone: take over, hand over, and the rules around both.</summary>
[Collection(SqlServerCollectionDefinition.Name)]
public sealed class FacilitatorApiTests(SqlServerFixture sql)
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private static Task<HttpResponseMessage> ChangeAsync(HttpClient client, string code, Guid? participantId = null) =>
        client.PostAsJsonAsync(
            $"/api/rooms/{code}/facilitator",
            participantId is null ? new { } : (object)new { participantId },
            ApiHarness.Json,
            Token);

    private static async Task<RoomSnapshot> SnapshotAsync(HttpClient client, string code)
    {
        using var response = await client.GetAsync($"/api/rooms/{code}", Token);
        response.EnsureSuccessStatusCode();
        return await ApiHarness.ReadAsync<RoomSnapshot>(response, Token);
    }

    /// <summary>A room with Ada as facilitator and the named people as voters or observers.</summary>
    private sealed class Room : IAsyncDisposable
    {
        private readonly List<HubConnection> _connections = [];

        public required ApiHarness Api { get; init; }

        public required string Code { get; init; }

        public required Dictionary<string, UserClient> Clients { get; init; }

        public required Dictionary<string, ParticipantSessionResponse> People { get; init; }

        public async Task<HubConnection> GoOnlineAsync(string name)
        {
            var connection = Api.CreateHubConnection(Code, Clients[name]);
            await connection.StartAsync(Token);
            _connections.Add(connection);
            return connection;
        }

        public async ValueTask DisposeAsync()
        {
            foreach (var connection in _connections)
            {
                await connection.DisposeAsync();
            }

            foreach (var client in Clients.Values)
            {
                client.Dispose();
            }

            await Api.DisposeAsync();
        }
    }

    private async Task<Room> OpenAsync(bool manualClock = false, params (string Name, ParticipantRole Role)[] others)
    {
        var api = await ApiHarness.StartAsync(sql, manualClock: manualClock);
        var clients = new Dictionary<string, UserClient> { ["Ada"] = api.CreateUser("Ada") };
        var ada = await ApiHarness.NewRoomAsync(clients["Ada"], cancellationToken: Token);
        var people = new Dictionary<string, ParticipantSessionResponse> { ["Ada"] = ada };
        foreach (var (name, role) in others)
        {
            clients[name] = api.CreateUser(name);
            using var joined = await ApiHarness.JoinAsync(clients[name], ada.Code, new { role }, Token);
            joined.EnsureSuccessStatusCode();
            people[name] = await ApiHarness.ReadAsync<ParticipantSessionResponse>(joined, Token);
        }

        return new Room { Api = api, Code = ada.Code, Clients = clients, People = people };
    }

    private static Task<Room> NewRoomAsync(FacilitatorApiTests t, params string[] voters) =>
        t.OpenAsync(false, [.. voters.Select(v => (v, ParticipantRole.Voter))]);

    private static async Task<List<Participant>> ParticipantsAsync(ApiHarness api)
    {
        await using var db = api.CreateDbContext();
        return await db.Participants.AsNoTracking().OrderBy(p => p.JoinedAt).ToListAsync(Token);
    }

    /// <summary>Collects FacilitatorChanged pushes of one connection.</summary>
    private sealed class Pushes : IDisposable
    {
        private readonly Channel<FacilitatorChangedEvent> _channel = Channel.CreateUnbounded<FacilitatorChangedEvent>();
        private readonly IDisposable _subscription;

        public Pushes(HubConnection connection)
        {
            _subscription = connection.On<FacilitatorChangedEvent>("FacilitatorChanged", e => _channel.Writer.TryWrite(e));
        }

        public async Task<FacilitatorChangedEvent> NextAsync()
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(Token);
            timeout.CancelAfter(TimeSpan.FromSeconds(10));
            return await _channel.Reader.ReadAsync(timeout.Token);
        }

        public async Task ExpectNoneAsync()
        {
            await Task.Delay(500, Token);
            Assert.False(_channel.Reader.TryRead(out _), "a FacilitatorChanged event arrived");
        }

        public void Dispose() => _subscription.Dispose();
    }

    // ------------------------------------------------------------------ take over

    [Fact]
    public async Task A_voter_can_take_over_and_the_former_facilitator_becomes_a_voter()
    {
        await using var room = await NewRoomAsync(this, "Grace");

        using var response = await ChangeAsync(room.Clients["Grace"], room.Code);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var snapshot = await ApiHarness.ReadAsync<RoomSnapshot>(response, Token);
        Assert.Equal(ParticipantRole.Facilitator, snapshot.You.Role);
        Assert.Equal(
            [("Ada", ParticipantRole.Voter), ("Grace", ParticipantRole.Facilitator)],
            snapshot.Participants.Select(p => (p.DisplayName, p.Role)));
        Assert.Equal(2, snapshot.FacilitatorRevision);
        Assert.Equal(FacilitatorChangeKind.TookOver, snapshot.FacilitatorActivity[0].Kind);
        Assert.Equal("Ada", snapshot.FacilitatorActivity[0].FromName);
        Assert.Equal("Grace", snapshot.FacilitatorActivity[0].ToName);
        Assert.Equal(FacilitatorChangeKind.Created, snapshot.FacilitatorActivity[1].Kind);

        await using var db = room.Api.CreateDbContext();
        var stored = await db.Rooms.SingleAsync(Token);
        Assert.Equal(room.People["Grace"].ParticipantId, stored.FacilitatorParticipantId);
        var change = await db.FacilitatorChanges.SingleAsync(c => c.Kind == FacilitatorChangeKind.TookOver, Token);
        Assert.Equal(room.People["Ada"].ParticipantId, change.FromParticipantId);
        Assert.Equal(room.People["Grace"].ParticipantId, change.ToParticipantId);
        Assert.Equal(room.People["Grace"].ParticipantId, change.ByParticipantId);
        Assert.Single(await ParticipantsAsync(room.Api), p => p.Role == ParticipantRole.Facilitator);
    }

    [Fact]
    public async Task An_observer_can_take_over_and_becomes_a_facilitator()
    {
        await using var room = await OpenAsync(false, ("Linus", ParticipantRole.Observer));

        using var response = await ChangeAsync(room.Clients["Linus"], room.Code);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(ParticipantRole.Facilitator, (await ApiHarness.ReadAsync<RoomSnapshot>(response, Token)).You.Role);
    }

    [Fact]
    public async Task Taking_over_works_while_the_facilitator_is_offline()
    {
        await using var room = await NewRoomAsync(this, "Grace");
        Assert.All(await ParticipantsAsync(room.Api), p => Assert.False(p.IsConnected));

        using var response = await ChangeAsync(room.Clients["Grace"], room.Code);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    [Fact]
    public async Task The_former_facilitator_loses_the_facilitator_powers_at_once_and_the_new_one_gets_them()
    {
        await using var room = await NewRoomAsync(this, "Grace");
        (await ChangeAsync(room.Clients["Grace"], room.Code)).EnsureSuccessStatusCode();

        using var adaAdds = await ApiHarness.AddStoryAsync(room.Clients["Ada"], room.Code, new { title = "From Ada" }, Token);
        using var adaCloses = await ApiHarness.CloseRoomHttpAsync(room.Clients["Ada"], room.Code, Token);
        using var graceAdds = await ApiHarness.AddStoryAsync(room.Clients["Grace"], room.Code, new { title = "From Grace" }, Token);

        Assert.Equal(HttpStatusCode.Forbidden, adaAdds.StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, adaCloses.StatusCode);
        Assert.Equal(HttpStatusCode.OK, graceAdds.StatusCode);
    }

    [Fact]
    public async Task Taking_over_when_you_already_are_the_facilitator_changes_nothing_and_pushes_nothing()
    {
        await using var room = await NewRoomAsync(this, "Grace");
        var hub = await room.GoOnlineAsync("Grace");
        using var pushes = new Pushes(hub);

        using var take = await ChangeAsync(room.Clients["Ada"], room.Code);
        using var assignSelf = await ChangeAsync(room.Clients["Ada"], room.Code, room.People["Ada"].ParticipantId);

        Assert.Equal(HttpStatusCode.OK, take.StatusCode);
        Assert.Equal(HttpStatusCode.OK, assignSelf.StatusCode);
        Assert.Equal(1, (await ApiHarness.ReadAsync<RoomSnapshot>(take, Token)).FacilitatorRevision);
        await pushes.ExpectNoneAsync();
        await using var db = room.Api.CreateDbContext();
        Assert.Equal(1, await db.FacilitatorChanges.CountAsync(Token));
    }

    // --------------------------------------------------------------------- assign

    [Fact]
    public async Task The_facilitator_can_hand_the_role_to_an_online_player()
    {
        await using var room = await NewRoomAsync(this, "Grace", "Linus");
        await room.GoOnlineAsync("Grace");

        using var response = await ChangeAsync(room.Clients["Ada"], room.Code, room.People["Grace"].ParticipantId);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var snapshot = await ApiHarness.ReadAsync<RoomSnapshot>(response, Token);
        Assert.Equal(ParticipantRole.Voter, snapshot.You.Role);
        Assert.Equal(
            [("Ada", ParticipantRole.Voter), ("Grace", ParticipantRole.Facilitator), ("Linus", ParticipantRole.Voter)],
            snapshot.Participants.Select(p => (p.DisplayName, p.Role)));
        var latest = snapshot.FacilitatorActivity[0];
        Assert.Equal(FacilitatorChangeKind.Assigned, latest.Kind);
        Assert.Equal("Ada", latest.ByName);
        Assert.Equal("Grace", latest.ToName);
    }

    [Fact]
    public async Task Only_the_facilitator_can_hand_the_role_to_someone_else()
    {
        await using var room = await NewRoomAsync(this, "Grace", "Linus");
        await room.GoOnlineAsync("Linus");

        using var response = await ChangeAsync(room.Clients["Grace"], room.Code, room.People["Linus"].ParticipantId);

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        var snapshot = await SnapshotAsync(room.Clients["Ada"], room.Code);
        Assert.Equal(ParticipantRole.Facilitator, snapshot.You.Role);
        Assert.Equal(1, snapshot.FacilitatorRevision);
    }

    [Fact]
    public async Task The_role_cannot_be_handed_to_someone_who_is_offline()
    {
        await using var room = await NewRoomAsync(this, "Grace");

        using var response = await ChangeAsync(room.Clients["Ada"], room.Code, room.People["Grace"].ParticipantId);

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Equal(1, (await SnapshotAsync(room.Clients["Ada"], room.Code)).FacilitatorRevision);
    }

    [Fact]
    public async Task The_role_cannot_be_handed_to_someone_whose_membership_was_revoked()
    {
        await using var room = await NewRoomAsync(this, "Grace");
        await room.GoOnlineAsync("Grace");
        await using (var db = room.Api.CreateDbContext())
        {
            await db.Users.Where(u => u.Login == "grace")
                .ExecuteUpdateAsync(s => s.SetProperty(u => u.MembershipState, PlanningPoker.Domain.Users.MembershipState.Revoked), Token);
        }

        using var response = await ChangeAsync(room.Clients["Ada"], room.Code, room.People["Grace"].ParticipantId);

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
    }

    [Fact]
    public async Task Handing_over_to_someone_who_is_not_in_the_room_is_404()
    {
        await using var room = await NewRoomAsync(this, "Grace");
        using var other = room.Api.CreateUser("Linus");
        var elsewhere = await ApiHarness.NewRoomAsync(other, cancellationToken: Token);

        using var unknown = await ChangeAsync(room.Clients["Ada"], room.Code, Guid.NewGuid());
        using var foreign = await ChangeAsync(room.Clients["Ada"], room.Code, elsewhere.ParticipantId);

        Assert.Equal(HttpStatusCode.NotFound, unknown.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, foreign.StatusCode);
    }

    [Fact]
    public async Task A_closed_room_keeps_its_facilitator()
    {
        await using var room = await NewRoomAsync(this, "Grace");
        await room.Api.CloseRoomAsync(room.Code, Token);

        using var response = await ChangeAsync(room.Clients["Grace"], room.Code);

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
    }

    // ---------------------------------------------------------------- who may ask

    [Fact]
    public async Task Only_a_signed_in_participant_of_the_room_can_ask()
    {
        await using var room = await NewRoomAsync(this, "Grace");
        using var signedOut = room.Api.CreateSignedOutClient();
        using var stranger = room.Api.CreateUser("Linus");

        using var anonymous = await ChangeAsync(signedOut, room.Code);
        using var notInRoom = await ChangeAsync(stranger, room.Code);
        using var noRoom = await ChangeAsync(stranger, "ZZZZZZ");

        Assert.Equal(HttpStatusCode.Unauthorized, anonymous.StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, notInRoom.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, noRoom.StatusCode);
    }

    // ------------------------------------------------------------------ rate limit

    [Fact]
    public async Task One_person_may_change_the_facilitator_once_every_three_seconds()
    {
        await using var room = await OpenAsync(true, ("Grace", ParticipantRole.Voter));

        using var first = await ChangeAsync(room.Clients["Grace"], room.Code);
        using var back = await ChangeAsync(room.Clients["Ada"], room.Code);
        using var tooSoon = await ChangeAsync(room.Clients["Grace"], room.Code);

        Assert.Equal(HttpStatusCode.OK, first.StatusCode);
        Assert.Equal(HttpStatusCode.OK, back.StatusCode);
        Assert.Equal(HttpStatusCode.TooManyRequests, tooSoon.StatusCode);
        Assert.True(tooSoon.Headers.RetryAfter?.Delta?.TotalSeconds > 0);
        Assert.Equal(1, (await SnapshotAsync(room.Clients["Ada"], room.Code)).FacilitatorActivity.Count(c => c.ToName == "Grace" && c.Kind == FacilitatorChangeKind.TookOver));

        room.Api.Clock!.Advance(FacilitatorChangeLimiter.Interval);
        using var later = await ChangeAsync(room.Clients["Grace"], room.Code);
        Assert.Equal(HttpStatusCode.OK, later.StatusCode);
    }

    [Fact]
    public async Task A_refused_change_does_not_use_up_the_persons_turn()
    {
        await using var room = await OpenAsync(true, ("Grace", ParticipantRole.Voter), ("Linus", ParticipantRole.Voter));

        using var refused = await ChangeAsync(room.Clients["Grace"], room.Code, room.People["Linus"].ParticipantId);
        using var allowed = await ChangeAsync(room.Clients["Grace"], room.Code);

        Assert.Equal(HttpStatusCode.Forbidden, refused.StatusCode);
        Assert.Equal(HttpStatusCode.OK, allowed.StatusCode);
    }

    // ------------------------------------------------------------------ concurrency

    [Fact]
    public async Task Simultaneous_take_overs_leave_exactly_one_facilitator_and_log_each_change()
    {
        var names = Enumerable.Range(1, 6).Select(i => $"User{i}").ToArray();
        await using var room = await NewRoomAsync(this, names);

        var answers = await Task.WhenAll(names.Select(async name =>
        {
            using var response = await ChangeAsync(room.Clients[name], room.Code);
            return response.StatusCode;
        }));

        Assert.All(answers, status => Assert.Equal(HttpStatusCode.OK, status));
        var people = await ParticipantsAsync(room.Api);
        var winner = Assert.Single(people, p => p.Role == ParticipantRole.Facilitator);
        await using var db = room.Api.CreateDbContext();
        var stored = await db.Rooms.SingleAsync(Token);
        Assert.Equal(winner.Id, stored.FacilitatorParticipantId);
        var changes = await db.FacilitatorChanges.OrderBy(c => c.At).ToListAsync(Token);
        Assert.Equal(names.Length + 1, changes.Count);
        Assert.Equal(winner.Id, changes[^1].ToParticipantId);
        // Each change starts from whoever held the role right before it: the history is one unbroken chain.
        for (var i = 1; i < changes.Count; i++)
        {
            Assert.Equal(changes[i - 1].ToParticipantId, changes[i].FromParticipantId);
        }
    }

    [Fact]
    public async Task The_database_itself_refuses_a_second_facilitator()
    {
        await using var room = await NewRoomAsync(this, "Grace");
        await using var db = room.Api.CreateDbContext();
        var grace = await db.Participants.SingleAsync(p => p.Id == room.People["Grace"].ParticipantId, Token);

        grace.Role = ParticipantRole.Facilitator;

        var ex = await Assert.ThrowsAsync<DbUpdateException>(() => db.SaveChangesAsync(Token));
        Assert.True(PlanningPoker.Infrastructure.Persistence.UniqueViolations.IsViolationOf(ex, PlanningPoker.Infrastructure.Persistence.UniqueViolations.FacilitatorIndex));
    }

    // ------------------------------------------------------------------- realtime

    [Fact]
    public async Task Everyone_in_the_room_is_told_when_the_facilitator_changes_and_other_rooms_are_not()
    {
        await using var room = await NewRoomAsync(this, "Grace", "Linus");
        var adaHub = await room.GoOnlineAsync("Ada");
        var linusHub = await room.GoOnlineAsync("Linus");
        using var adaPushes = new Pushes(adaHub);
        using var linusPushes = new Pushes(linusHub);
        using var elsewhereClient = room.Api.CreateUser("Margaret");
        var elsewhere = await ApiHarness.NewRoomAsync(elsewhereClient, cancellationToken: Token);
        await using var elsewhereHub = room.Api.CreateHubConnection(elsewhere.Code, elsewhere);
        using var elsewherePushes = new Pushes(elsewhereHub);
        await elsewhereHub.StartAsync(Token);

        (await ChangeAsync(room.Clients["Grace"], room.Code)).EnsureSuccessStatusCode();

        foreach (var pushes in new[] { adaPushes, linusPushes })
        {
            var pushed = await pushes.NextAsync();
            Assert.Equal(2, pushed.Revision);
            Assert.Equal(FacilitatorChangeKind.TookOver, pushed.Change.Kind);
            Assert.Equal(room.People["Ada"].ParticipantId, pushed.Change.FromParticipantId);
            Assert.Equal(room.People["Grace"].ParticipantId, pushed.Change.ToParticipantId);
            Assert.Equal("Grace", pushed.Change.ByName);
        }

        await elsewherePushes.ExpectNoneAsync();
    }

    [Fact]
    public async Task A_late_snapshot_lists_the_latest_ten_changes_newest_first()
    {
        await using var room = await OpenAsync(true, ("Grace", ParticipantRole.Voter));
        for (var i = 0; i < 12; i++)
        {
            var who = i % 2 == 0 ? "Grace" : "Ada";
            using var response = await ChangeAsync(room.Clients[who], room.Code);
            response.EnsureSuccessStatusCode();
            room.Api.Clock!.Advance(TimeSpan.FromSeconds(4));
        }

        var snapshot = await SnapshotAsync(room.Clients["Ada"], room.Code);

        Assert.Equal(13, snapshot.FacilitatorRevision);
        Assert.Equal(10, snapshot.FacilitatorActivity.Count);
        Assert.Equal(snapshot.FacilitatorActivity.OrderByDescending(c => c.At).Select(c => c.At), snapshot.FacilitatorActivity.Select(c => c.At));
        Assert.Equal("Ada", snapshot.FacilitatorActivity[0].ToName);
    }

    // --------------------------------------------------------------------- exports

    [Fact]
    public async Task The_exports_carry_the_logins_and_the_facilitator_changes()
    {
        await using var room = await NewRoomAsync(this, "Grace");
        (await ChangeAsync(room.Clients["Grace"], room.Code)).EnsureSuccessStatusCode();

        using var history = await ApiHarness.GetHistoryAsync(room.Clients["Grace"], room.Code, Token);
        history.EnsureSuccessStatusCode();
        var body = await ApiHarness.ReadAsync<RoomHistory>(history, Token);
        using var csv = await ApiHarness.ExportCsvAsync(room.Clients["Grace"], room.Code, Token);
        using var json = await ApiHarness.ExportJsonAsync(room.Clients["Grace"], room.Code, Token);

        Assert.Equal(["Created", "TookOver"], body.FacilitatorChanges.Select(c => c.Kind.ToString()).Order());
        Assert.Contains("\"facilitatorChanges\"", await json.Content.ReadAsStringAsync(Token), StringComparison.Ordinal);
        Assert.Contains("Participant,Login,Role", await csv.Content.ReadAsStringAsync(Token), StringComparison.Ordinal);
    }
}
