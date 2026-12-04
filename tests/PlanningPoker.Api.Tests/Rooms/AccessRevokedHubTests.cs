using System.Net;
using Microsoft.AspNetCore.SignalR.Client;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using PlanningPoker.Api.Auth;
using PlanningPoker.Api.Tests.Persistence;
using PlanningPoker.Domain.Users;

namespace PlanningPoker.Api.Tests.Rooms;

/// <summary>Someone taken out of the organization is told (accessRevoked) and their open rooms are closed at once.</summary>
[Collection(SqlServerCollectionDefinition.Name)]
public sealed class AccessRevokedHubTests(SqlServerFixture sql)
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private static async Task<bool> WaitAsync(Task task)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(Token);
        // Generous: a passing run does not wait for it, and a busy machine can take a while to deliver a hub message.
        timeout.CancelAfter(TimeSpan.FromSeconds(45));
        try
        {
            await task.WaitAsync(timeout.Token);
            return true;
        }
        catch (OperationCanceledException) when (!Token.IsCancellationRequested)
        {
            return false;
        }
    }

    private sealed class Watch : IDisposable
    {
        private readonly TaskCompletionSource _revoked = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private readonly TaskCompletionSource _closed = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private readonly TaskCompletionSource _ready = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private readonly IDisposable _subscription;
        private readonly IDisposable _snapshotSubscription;

        public Watch(HubConnection connection)
        {
            _subscription = connection.On("AccessRevoked", () => _revoked.TrySetResult());
            // StartAsync returns when the handshake is done, which can be before the server has registered the
            // connection. The snapshot is the last thing the server sends while connecting, so it marks "registered".
            _snapshotSubscription = connection.On<System.Text.Json.JsonElement>("Snapshot", _ => _ready.TrySetResult());
            connection.Closed += _ =>
            {
                _closed.TrySetResult();
                return Task.CompletedTask;
            };
        }

        public Task Ready => _ready.Task;

        public Task Revoked => _revoked.Task;

        public Task Closed => _closed.Task;

        public void Dispose()
        {
            _subscription.Dispose();
            _snapshotSubscription.Dispose();
        }
    }

    [Fact]
    public async Task The_periodic_check_tells_a_removed_member_and_closes_their_connection()
    {
        await using var api = await ApiHarness.StartAsync(sql, manualClock: true);
        using var ada = api.CreateUser("Ada");
        using var grace = api.CreateUser("Grace");
        var room = await ApiHarness.NewRoomAsync(ada, cancellationToken: Token);
        using var joined = await ApiHarness.JoinAsync(grace, room.Code, new { }, Token);
        joined.EnsureSuccessStatusCode();
        var graceSession = await ApiHarness.ReadAsync<PlanningPoker.Api.Rooms.ParticipantSessionResponse>(joined, Token);
        await using var adaHub = api.CreateHubConnection(room.Code, ada);
        await using var graceHub = api.CreateHubConnection(room.Code, graceSession);
        using var adaWatch = new Watch(adaHub);
        using var graceWatch = new Watch(graceHub);
        await adaHub.StartAsync(Token);
        await graceHub.StartAsync(Token);
        Assert.True(await WaitAsync(adaWatch.Ready), "the server never finished connecting Ada");
        Assert.True(await WaitAsync(graceWatch.Ready), "the server never finished connecting Grace");

        api.GitHub!.RemoveFromOrganization("grace");
        api.Clock!.Advance(TimeSpan.FromMinutes(15));
        await using (var scope = api.Services.CreateAsyncScope())
        {
            var summary = await scope.ServiceProvider.GetRequiredService<MembershipChecker>().RunOnceAsync(Token);
            Assert.Equal(1, summary.Revoked);
        }

        Assert.True(await WaitAsync(graceWatch.Revoked), "accessRevoked never arrived");
        Assert.True(await WaitAsync(graceWatch.Closed), "the connection stayed open");
        Assert.Equal(HubConnectionState.Disconnected, graceHub.State);
        // Everyone else stays connected.
        Assert.Equal(HubConnectionState.Connected, adaHub.State);
        Assert.False(adaWatch.Revoked.IsCompleted);

        // And the removed member cannot connect again, nor use the API.
        await using var again = api.CreateHubConnection(room.Code, graceSession);
        var ex = await Assert.ThrowsAsync<HttpRequestException>(() => again.StartAsync(Token));
        Assert.Equal(HttpStatusCode.Unauthorized, ex.StatusCode);
        using var snapshot = await grace.GetAsync($"/api/rooms/{room.Code}", Token);
        Assert.Equal(HttpStatusCode.Forbidden, snapshot.StatusCode);
    }

    [Fact]
    public async Task A_known_member_refused_at_sign_in_is_cut_off_at_once_too()
    {
        await using var api = await ApiHarness.StartAsync(sql);
        using var ada = api.CreateUser("Ada");
        var room = await ApiHarness.NewRoomAsync(ada, cancellationToken: Token);
        await using var hub = api.CreateHubConnection(room.Code, room);
        using var watch = new Watch(hub);
        await hub.StartAsync(Token);
        Assert.True(await WaitAsync(watch.Ready), "the server never finished connecting");

        api.GitHub!.RemoveFromOrganization("ada");
        using var attempt = await api.SignInAsync("ada", cancellationToken: Token);

        Assert.StartsWith("/access-denied?reason=not-member", attempt.Location!.OriginalString, StringComparison.Ordinal);
        Assert.True(await WaitAsync(watch.Revoked), "accessRevoked never arrived");
        Assert.True(await WaitAsync(watch.Closed), "the connection stayed open");
        Assert.Equal(MembershipState.Revoked, (await UsersAsync(api)).Single().MembershipState);
    }

    [Fact]
    public async Task A_member_who_is_still_in_the_organization_stays_connected_through_a_check()
    {
        await using var api = await ApiHarness.StartAsync(sql, manualClock: true);
        using var ada = api.CreateUser("Ada");
        var room = await ApiHarness.NewRoomAsync(ada, cancellationToken: Token);
        await using var hub = api.CreateHubConnection(room.Code, room);
        using var watch = new Watch(hub);
        await hub.StartAsync(Token);
        Assert.True(await WaitAsync(watch.Ready), "the server never finished connecting");

        api.Clock!.Advance(TimeSpan.FromMinutes(15));
        await using (var scope = api.Services.CreateAsyncScope())
        {
            var summary = await scope.ServiceProvider.GetRequiredService<MembershipChecker>().RunOnceAsync(Token);
            Assert.Equal(0, summary.Revoked);
        }

        await Task.Delay(_userConnectionsGrace, Token);
        Assert.False(watch.Revoked.IsCompleted);
        Assert.Equal(HubConnectionState.Connected, hub.State);
    }

    private static readonly TimeSpan _userConnectionsGrace = TimeSpan.FromMilliseconds(700);

    private static async Task<List<User>> UsersAsync(ApiHarness api)
    {
        await using var db = api.CreateDbContext();
        return await db.Users.AsNoTracking().ToListAsync(Token);
    }
}
