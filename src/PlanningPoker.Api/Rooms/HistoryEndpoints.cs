using Microsoft.AspNetCore.Http.HttpResults;
using PlanningPoker.Domain.Rooms;

namespace PlanningPoker.Api.Rooms;

internal static class HistoryEndpoints
{
    public static IEndpointRouteBuilder MapHistoryEndpoints(this IEndpointRouteBuilder app)
    {
        ArgumentNullException.ThrowIfNull(app);

        var group = app.MapGroup("/api/rooms/{code}").WithTags("History");

        group.AddEndpointFilter(async (context, next) =>
        {
            context.HttpContext.Response.Headers.CacheControl = "no-store";
            return await next(context);
        });

        group.MapGet("/history", GetHistoryAsync)
            .WithName("GetRoomHistory")
            .WithSummary("Story-by-story history, including every voting round.")
            .WithDescription(
                "Available to every participant, including after the room is closed. Cards from a round stay hidden until that round has been revealed.");

        group.MapGet("/export.json", ExportJsonAsync)
            .WithName("ExportRoomJson")
            .WithSummary("Download the room history as JSON (facilitator only).")
            .WithDescription("Works after the room is closed. Unrevealed cards are not included.");

        group.MapGet("/export.csv", ExportCsvAsync)
            .WithName("ExportRoomCsv")
            .WithSummary("Download the room history as CSV (facilitator only).")
            .WithDescription(
                "Works after the room is closed. Cells that look like spreadsheet formulas are prefixed with a quote. Unrevealed cards are not included.");

        return app;
    }

    private static async Task<Results<Ok<RoomHistory>, ProblemHttpResult>> GetHistoryAsync(
        string code,
        RoomService rooms,
        HistoryService history,
        HttpContext http,
        CancellationToken cancellationToken)
    {
        ProblemHttpResult? problem = null;
        var access = await RoomAccess.TryAuthenticateAsync(code, rooms, http, p => problem = p, cancellationToken);
        if (access is not var (room, _))
        {
            return problem!;
        }

        return TypedResults.Ok(await history.BuildAsync(room, cancellationToken));
    }

    private static Task<Results<FileContentHttpResult, ProblemHttpResult>> ExportJsonAsync(
        string code,
        RoomService rooms,
        HistoryService history,
        HttpContext http,
        CancellationToken cancellationToken)
    {
        return ExportAsync(code, rooms, history, http, csv: false, cancellationToken);
    }

    private static Task<Results<FileContentHttpResult, ProblemHttpResult>> ExportCsvAsync(
        string code,
        RoomService rooms,
        HistoryService history,
        HttpContext http,
        CancellationToken cancellationToken)
    {
        return ExportAsync(code, rooms, history, http, csv: true, cancellationToken);
    }

    private static async Task<Results<FileContentHttpResult, ProblemHttpResult>> ExportAsync(
        string code,
        RoomService rooms,
        HistoryService history,
        HttpContext http,
        bool csv,
        CancellationToken cancellationToken)
    {
        ProblemHttpResult? problem = null;
        var access = await RoomAccess.TryAuthenticateAsync(code, rooms, http, p => problem = p, cancellationToken);
        if (access is not var (room, participant))
        {
            return problem!;
        }

        if (!RoomPermissions.CanExport(participant.Role))
        {
            return TypedResults.Problem(
                title: "Only the facilitator can export",
                detail: "Ask the facilitator to download the CSV or JSON file.",
                statusCode: StatusCodes.Status403Forbidden);
        }

        var body = await history.BuildAsync(room, cancellationToken);
        if (csv)
        {
            return TypedResults.File(
                HistoryService.ToCsv(body),
                contentType: "text/csv; charset=utf-8",
                fileDownloadName: HistoryService.FileName(room.Code, "csv"));
        }

        return TypedResults.File(
            HistoryService.ToJson(body),
            contentType: "application/json; charset=utf-8",
            fileDownloadName: HistoryService.FileName(room.Code, "json"));
    }
}
