using Microsoft.AspNetCore.SignalR;
using Microsoft.EntityFrameworkCore;
using PlanningPoker.Infrastructure.Persistence;

namespace PlanningPoker.Api.Realtime;

/// <summary>
/// Tracks who is connected. A participant is online while at least one of their connections (browser tabs) is
/// open, so a page refresh or a second tab does not make them flap. Counts live in memory, which is right for
/// the single-instance deployment in the plan; the Participant row mirrors the state (<c>IsConnected</c>,
/// <c>LastSeenAt</c>, <c>LeftAt</c>) so it survives in the database. All changes go through one gate so the
/// database and the pushed events stay in the same order.
/// </summary>
internal sealed class PresenceService(
    IServiceScopeFactory scopes,
    IHubContext<RoomHub, IRoomClient> hub,
    TimeProvider clock) : IDisposable
{
    private readonly SemaphoreSlim _gate = new(1, 1);
    private readonly Dictionary<Guid, int> _connections = [];

    public void Dispose() => _gate.Dispose();

    public Task ConnectedAsync(Guid roomId, Guid participantId, CancellationToken cancellationToken) =>
        ChangeAsync(roomId, participantId, 1, cancellationToken);

    public Task DisconnectedAsync(Guid roomId, Guid participantId) =>
        ChangeAsync(roomId, participantId, -1, CancellationToken.None);

    private void SetCount(Guid participantId, int count)
    {
        if (count == 0)
        {
            _connections.Remove(participantId);
        }
        else
        {
            _connections[participantId] = count;
        }
    }

    private async Task ChangeAsync(Guid roomId, Guid participantId, int delta, CancellationToken cancellationToken)
    {
        await _gate.WaitAsync(cancellationToken);
        _connections.TryGetValue(participantId, out var before);
        try
        {
            var after = Math.Max(0, before + delta);
            SetCount(participantId, after);

            var wasOnline = before > 0;
            var isOnline = after > 0;
            if (wasOnline == isOnline)
            {
                return;
            }

            var now = clock.GetUtcNow();
            DateTimeOffset? leftAt = isOnline ? null : now;
            await using (var scope = scopes.CreateAsyncScope())
            {
                var db = scope.ServiceProvider.GetRequiredService<PlanningPokerDbContext>();
                await db.Participants
                    .Where(p => p.Id == participantId)
                    .ExecuteUpdateAsync(
                        s => s
                            .SetProperty(p => p.IsConnected, isOnline)
                            .SetProperty(p => p.LastSeenAt, now)
                            .SetProperty(p => p.LeftAt, leftAt),
                        cancellationToken);
            }

            await hub.Clients.Group(RoomGroups.Name(roomId))
                .PresenceChanged(new PresenceChange(participantId, isOnline, now));
        }
        catch
        {
            // The change did not complete, so do not remember it: a failed connect must not leave someone online.
            SetCount(participantId, before);
            throw;
        }
        finally
        {
            _gate.Release();
        }
    }
}

/// <summary>
/// At startup nobody is connected, so clear <c>IsConnected</c> flags left behind by a previous process. A
/// database that is not reachable yet is logged, not fatal: the API starts and the rooms endpoints answer 500
/// until it is.
/// </summary>
internal sealed partial class PresenceReset(IServiceScopeFactory scopes, ILogger<PresenceReset> logger) : IHostedService
{
    private static readonly TimeSpan _startupTimeout = TimeSpan.FromSeconds(10);

    public async Task StartAsync(CancellationToken cancellationToken)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(_startupTimeout);
        try
        {
            await using var scope = scopes.CreateAsyncScope();
            var db = scope.ServiceProvider.GetRequiredService<PlanningPokerDbContext>();
            var cleared = await db.Participants
                .Where(p => p.IsConnected)
                .ExecuteUpdateAsync(s => s.SetProperty(p => p.IsConnected, false), timeout.Token);
            if (cleared > 0)
            {
                LogCleared(logger, cleared);
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
        {
            LogSkipped(logger, ex);
        }
    }

    public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    [LoggerMessage(Level = LogLevel.Information, Message = "Cleared {Count} stale connected flags from a previous run.")]
    private static partial void LogCleared(ILogger logger, int count);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Could not reset presence flags at startup; the database may not be reachable yet.")]
    private static partial void LogSkipped(ILogger logger, Exception exception);
}
