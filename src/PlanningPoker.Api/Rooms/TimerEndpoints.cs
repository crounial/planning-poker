using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.SignalR;
using PlanningPoker.Api.Realtime;
using PlanningPoker.Domain.Rooms;

namespace PlanningPoker.Api.Rooms;

internal static class TimerEndpoints
{
    public static IEndpointRouteBuilder MapTimerEndpoints(this IEndpointRouteBuilder app)
    {
        ArgumentNullException.ThrowIfNull(app);

        var group = app.MapGroup("/api/rooms/{code}/timer").WithTags("Timer");

        group.AddEndpointFilter(async (context, next) =>
        {
            context.HttpContext.Response.Headers.CacheControl = "no-store";
            return await next(context);
        });

        group.MapPost("/start", StartAsync)
            .WithName("StartTimer")
            .WithSummary("Start or resume the room countdown (facilitator only).")
            .WithDescription(
                "A paused timer resumes its remaining time. Otherwise the body may supply Seconds (1 to 3600), "
                + "or the room's default is used. Expiry notifies the room; it does not reveal the cards.");

        group.MapPost("/pause", PauseAsync)
            .WithName("PauseTimer")
            .WithSummary("Pause a running countdown (facilitator only).");

        group.MapPost("/reset", ResetAsync)
            .WithName("ResetTimer")
            .WithSummary("Stop the countdown and restore the room's default duration (facilitator only).");

        return app;
    }

    private static async Task<Results<Ok<TimerChangedEvent>, ValidationProblem, ProblemHttpResult>> StartAsync(
        string code,
        StartTimerRequest? request,
        RoomService rooms,
        TimerService timers,
        IHubContext<RoomHub, IRoomClient> hub,
        HttpContext http,
        CancellationToken cancellationToken)
    {
        if (!RoomRequestValidation.TryValidateStartTimer(request, out var valid, out var errors))
        {
            return TypedResults.ValidationProblem(errors);
        }

        return await CompleteAsync(
            code, rooms, http, (room, participant, token) => timers.StartAsync(room, participant, valid!.Seconds, token), hub, cancellationToken);
    }

    private static Task<Results<Ok<TimerChangedEvent>, ValidationProblem, ProblemHttpResult>> PauseAsync(
        string code,
        RoomService rooms,
        TimerService timers,
        IHubContext<RoomHub, IRoomClient> hub,
        HttpContext http,
        CancellationToken cancellationToken)
    {
        return CompleteAsync(code, rooms, http, timers.PauseAsync, hub, cancellationToken);
    }

    private static Task<Results<Ok<TimerChangedEvent>, ValidationProblem, ProblemHttpResult>> ResetAsync(
        string code,
        RoomService rooms,
        TimerService timers,
        IHubContext<RoomHub, IRoomClient> hub,
        HttpContext http,
        CancellationToken cancellationToken)
    {
        return CompleteAsync(code, rooms, http, timers.ResetAsync, hub, cancellationToken);
    }

    private static async Task<Results<Ok<TimerChangedEvent>, ValidationProblem, ProblemHttpResult>> CompleteAsync(
        string code,
        RoomService rooms,
        HttpContext http,
        Func<Room, Participant, CancellationToken, Task<TimerCommandOutcome>> run,
        IHubContext<RoomHub, IRoomClient> hub,
        CancellationToken cancellationToken)
    {
        ProblemHttpResult? problem = null;
        var access = await RoomAccess.TryAuthenticateAsync(code, rooms, http, p => problem = p, cancellationToken);
        if (access is not var (room, participant))
        {
            return problem!;
        }

        var outcome = await run(room, participant, cancellationToken);
        switch (outcome.Status)
        {
            case TimerCommandStatus.Applied:
                var change = new TimerChangedEvent(outcome.Timer!);
                await hub.Clients.Group(RoomGroups.Name(room.Id)).TimerChanged(change);
                return TypedResults.Ok(change);
            case TimerCommandStatus.NotFacilitator:
                return TypedResults.Problem(
                    title: "Only the facilitator can control the timer",
                    detail: "Ask the facilitator to start, pause, or reset the countdown.",
                    statusCode: StatusCodes.Status403Forbidden);
            case TimerCommandStatus.RoomClosed:
                return TypedResults.Problem(
                    title: "This room is closed",
                    detail: "The countdown cannot be changed after the room is closed.",
                    statusCode: StatusCodes.Status409Conflict);
            case TimerCommandStatus.NotRunning:
                return TypedResults.Problem(
                    title: "The timer is not running",
                    detail: "Start a countdown before pausing it.",
                    statusCode: StatusCodes.Status409Conflict);
            case TimerCommandStatus.NeedsDuration:
                return TypedResults.ValidationProblem(new Dictionary<string, string[]>
                {
                    [nameof(StartTimerRequest.Seconds)] =
                        ["Seconds is required when the room has no default timer."],
                });
            default:
                throw new InvalidOperationException($"Unhandled timer status {outcome.Status}.");
        }
    }
}
