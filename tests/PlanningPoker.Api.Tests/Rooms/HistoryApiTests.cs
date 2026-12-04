using System.Net;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.SignalR.Client;
using Microsoft.EntityFrameworkCore;
using PlanningPoker.Api.Rooms;
using PlanningPoker.Api.Tests.Persistence;
using PlanningPoker.Domain.Rooms;
using PlanningPoker.Domain.Voting;

namespace PlanningPoker.Api.Tests.Rooms;

[Collection(SqlServerCollectionDefinition.Name)]
public sealed class HistoryApiTests(SqlServerFixture sql)
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public async Task History_lists_every_round_and_hides_cards_until_they_are_revealed()
    {
        var (api, ada, grace, _) = await OpenAsync();
        await using var _ = api;
        using var facilitator = api.CreateClientFor(ada);
        using var voter = api.CreateClientFor(grace);

        var empty = await HistoryAsync(facilitator, ada.Code);
        var firstStory = Assert.Single(empty.Stories);
        Assert.Equal("Story 1", firstStory.Title);
        var open = Assert.Single(firstStory.Rounds);
        Assert.Equal((1, false, 0), (open.Round, open.Revealed, open.Votes.Count));

        (await ApiHarness.VoteAsync(facilitator, ada.Code, "5", Token)).EnsureSuccessStatusCode();
        (await ApiHarness.VoteAsync(voter, ada.Code, "8", Token)).EnsureSuccessStatusCode();
        var hidden = await HistoryAsync(voter, ada.Code);
        var hiddenRound = Assert.Single(Assert.Single(hidden.Stories).Rounds);
        Assert.False(hiddenRound.Revealed);
        Assert.Equal(2, hiddenRound.Votes.Count);
        Assert.All(hiddenRound.Votes, v => Assert.Null(v.Card));
        Assert.Null(hiddenRound.Stats);

        (await ApiHarness.RevealAsync(facilitator, ada.Code, Token)).EnsureSuccessStatusCode();
        (await ApiHarness.RevoteAsync(facilitator, ada.Code, Token)).EnsureSuccessStatusCode();
        (await ApiHarness.VoteAsync(facilitator, ada.Code, "5", Token)).EnsureSuccessStatusCode();
        (await ApiHarness.VoteAsync(voter, ada.Code, "5", Token)).EnsureSuccessStatusCode();
        (await ApiHarness.RevealAsync(facilitator, ada.Code, Token)).EnsureSuccessStatusCode();

        var history = await HistoryAsync(voter, ada.Code);
        var story = Assert.Single(history.Stories);
        Assert.Equal((StoryStatus.Revealed, 2, "5"), (story.Status, story.CurrentRound, story.FinalEstimate));
        Assert.Equal(2, story.Rounds.Count);

        var round1 = story.Rounds[0];
        Assert.True(round1.Revealed);
        Assert.Null(round1.FinalEstimate);
        Assert.Equal(["5", "8"], round1.Votes.Select(v => v.Card).OrderBy(c => c).ToArray());
        Assert.Equal(Consensus.Near, round1.Stats?.Consensus);

        var round2 = story.Rounds[1];
        Assert.True(round2.Revealed);
        Assert.Equal("5", round2.FinalEstimate);
        Assert.Equal(["5", "5"], round2.Votes.Select(v => v.Card).ToArray());
        Assert.Equal(Consensus.Full, round2.Stats?.Consensus);
        Assert.NotNull(round2.RevealedAt);

        await using var db = api.CreateDbContext();
        Assert.Equal(4, await db.Votes.CountAsync(Token));
        Assert.Equal(2, await db.Votes.CountAsync(v => v.Round == 1, Token));
        Assert.Equal(2, await db.Votes.CountAsync(v => v.Round == 2, Token));
    }

    [Fact]
    public async Task The_facilitator_can_export_json_and_csv_and_formula_like_cells_are_guarded()
    {
        var (api, ada, grace, _) = await OpenAsync();
        await using var _ = api;
        using var facilitator = api.CreateClientFor(ada);
        using var voter = api.CreateClientFor(grace);

        (await ApiHarness.VoteAsync(facilitator, ada.Code, "5", Token)).EnsureSuccessStatusCode();
        (await ApiHarness.VoteAsync(voter, ada.Code, "5", Token)).EnsureSuccessStatusCode();
        (await ApiHarness.RevealAsync(facilitator, ada.Code, Token)).EnsureSuccessStatusCode();
        (await ApiHarness.AddStoryAsync(
            facilitator, ada.Code, new { title = "=1+1", description = "@SUM(A1)" }, Token))
            .EnsureSuccessStatusCode();

        using var jsonResponse = await ApiHarness.ExportJsonAsync(facilitator, ada.Code, Token);
        Assert.Equal(HttpStatusCode.OK, jsonResponse.StatusCode);
        Assert.Contains("no-store", jsonResponse.Headers.CacheControl?.ToString(), StringComparison.Ordinal);
        Assert.Equal("application/json; charset=utf-8", jsonResponse.Content.Headers.ContentType?.ToString());
        Assert.Contains(
            $"planning-poker-{ada.Code}.json",
            jsonResponse.Content.Headers.ContentDisposition?.ToString(),
            StringComparison.Ordinal);
        var exported = JsonSerializer.Deserialize<RoomHistory>(
            await jsonResponse.Content.ReadAsStringAsync(Token), ApiHarness.Json)!;
        Assert.Equal(["Story 1", "=1+1"], exported.Stories.Select(s => s.Title).ToArray());
        Assert.Equal("5", exported.Stories[0].FinalEstimate);
        Assert.Equal("@SUM(A1)", exported.Stories[1].Description);

        using var csvResponse = await ApiHarness.ExportCsvAsync(facilitator, ada.Code, Token);
        Assert.Equal(HttpStatusCode.OK, csvResponse.StatusCode);
        Assert.Equal("text/csv; charset=utf-8", csvResponse.Content.Headers.ContentType?.ToString());
        Assert.Contains(
            $"planning-poker-{ada.Code}.csv",
            csvResponse.Content.Headers.ContentDisposition?.ToString(),
            StringComparison.Ordinal);
        var bytes = await csvResponse.Content.ReadAsByteArrayAsync(Token);
        Assert.True(bytes is [0xEF, 0xBB, 0xBF, ..]);
        var csv = Encoding.UTF8.GetString(bytes);
        Assert.Contains("\r\n", csv, StringComparison.Ordinal);
        Assert.Contains("'=1+1", csv, StringComparison.Ordinal);
        Assert.Contains("'@SUM(A1)", csv, StringComparison.Ordinal);
        Assert.DoesNotContain(",=1+1", csv, StringComparison.Ordinal);
        Assert.DoesNotContain(",@SUM(A1)", csv, StringComparison.Ordinal);
        Assert.Contains("Story 1", csv, StringComparison.Ordinal);
        Assert.Contains(",5,", csv, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_voter_or_observer_can_read_history_but_cannot_export_or_close_the_room()
    {
        var (api, ada, grace, linus) = await OpenAsync();
        await using var _ = api;
        using var facilitator = api.CreateClientFor(ada);
        using var voter = api.CreateClientFor(grace);
        using var observer = api.CreateClientFor(linus);

        using var voterHistory = await ApiHarness.GetHistoryAsync(voter, ada.Code, Token);
        using var observerHistory = await ApiHarness.GetHistoryAsync(observer, ada.Code, Token);
        Assert.Equal(HttpStatusCode.OK, voterHistory.StatusCode);
        Assert.Equal(HttpStatusCode.OK, observerHistory.StatusCode);

        using var voterCsv = await ApiHarness.ExportCsvAsync(voter, ada.Code, Token);
        using var observerJson = await ApiHarness.ExportJsonAsync(observer, ada.Code, Token);
        using var voterClose = await ApiHarness.CloseRoomHttpAsync(voter, ada.Code, Token);
        using var observerClose = await ApiHarness.CloseRoomHttpAsync(observer, ada.Code, Token);
        Assert.Equal(HttpStatusCode.Forbidden, voterCsv.StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, observerJson.StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, voterClose.StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, observerClose.StatusCode);

        using var closed = await ApiHarness.CloseRoomHttpAsync(facilitator, ada.Code, Token);
        Assert.Equal(HttpStatusCode.OK, closed.StatusCode);
        Assert.Contains("no-store", closed.Headers.CacheControl?.ToString(), StringComparison.Ordinal);
        var change = await ApiHarness.ReadAsync<RoomClosedEvent>(closed, Token);
        Assert.NotEqual(default, change.ClosedAt);

        using var already = await ApiHarness.CloseRoomHttpAsync(facilitator, ada.Code, Token);
        Assert.Equal(HttpStatusCode.Conflict, already.StatusCode);
    }

    [Fact]
    public async Task A_closed_rooms_history_and_export_remain_available_and_nothing_is_deleted()
    {
        var (api, ada, grace, _) = await OpenAsync();
        await using var _ = api;
        using var facilitator = api.CreateClientFor(ada);
        using var voter = api.CreateClientFor(grace);

        (await ApiHarness.VoteAsync(facilitator, ada.Code, "5", Token)).EnsureSuccessStatusCode();
        (await ApiHarness.VoteAsync(voter, ada.Code, "8", Token)).EnsureSuccessStatusCode();
        (await ApiHarness.RevealAsync(facilitator, ada.Code, Token)).EnsureSuccessStatusCode();
        (await ApiHarness.AddStoryAsync(facilitator, ada.Code, new { title = "Login page" }, Token))
            .EnsureSuccessStatusCode();

        using var close = await ApiHarness.CloseRoomHttpAsync(facilitator, ada.Code, Token);
        close.EnsureSuccessStatusCode();

        using var voteAfter = await ApiHarness.VoteAsync(facilitator, ada.Code, "3", Token);
        Assert.Equal(HttpStatusCode.Conflict, voteAfter.StatusCode);

        var history = await HistoryAsync(facilitator, ada.Code);
        Assert.Equal(RoomStatus.Closed, history.Room.Status);
        Assert.NotNull(history.Room.ClosedAt);
        Assert.Equal(["Story 1", "Login page"], history.Stories.Select(s => s.Title).ToArray());
        Assert.Null(history.Stories[0].FinalEstimate);
        Assert.Equal(["5", "8"], history.Stories[0].Rounds[0].Votes.Select(v => v.Card).OrderBy(c => c).ToArray());

        using var csv = await ApiHarness.ExportCsvAsync(facilitator, ada.Code, Token);
        csv.EnsureSuccessStatusCode();
        var text = Encoding.UTF8.GetString(await csv.Content.ReadAsByteArrayAsync(Token));
        Assert.Contains("Closed", text, StringComparison.Ordinal);
        Assert.Contains("Login page", text, StringComparison.Ordinal);
        Assert.Contains("Story 1", text, StringComparison.Ordinal);

        using var json = await ApiHarness.ExportJsonAsync(facilitator, ada.Code, Token);
        json.EnsureSuccessStatusCode();

        await using var db = api.CreateDbContext();
        var room = await db.Rooms.AsNoTracking().SingleAsync(Token);
        Assert.Equal(RoomStatus.Closed, room.Status);
        Assert.NotNull(room.ClosedAt);
        Assert.Equal(2, await db.Stories.CountAsync(Token));
        Assert.Equal(2, await db.Votes.CountAsync(Token));
        Assert.Equal(3, await db.Participants.CountAsync(Token));
    }

    [Fact]
    public async Task History_and_export_need_a_participant_token()
    {
        var (api, ada, _, _) = await OpenAsync();
        await using var _ = api;
        using var client = api.CreateSignedOutClient();
        using var signedIn = api.CreateUser("Grace");

        using var history = await ApiHarness.GetHistoryAsync(client, ada.Code, Token);
        using var csv = await ApiHarness.ExportCsvAsync(client, ada.Code, Token);
        using var missing = await ApiHarness.GetHistoryAsync(signedIn, "ZZZZZZ", Token);
        Assert.Equal(HttpStatusCode.Unauthorized, history.StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, csv.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, missing.StatusCode);
    }

    [Fact]
    public async Task Closing_the_room_is_pushed_to_everyone()
    {
        var (api, ada, grace, _) = await OpenAsync();
        await using var _ = api;
        await using var graceHub = api.CreateHubConnection(ada.Code, grace);
        var closed = new TaskCompletionSource<RoomClosedEvent>(TaskCreationOptions.RunContinuationsAsynchronously);
        graceHub.On<RoomClosedEvent>("RoomClosed", ev => closed.TrySetResult(ev));
        await graceHub.StartAsync(Token);

        using var facilitator = api.CreateClientFor(ada);
        using var response = await ApiHarness.CloseRoomHttpAsync(facilitator, ada.Code, Token);
        response.EnsureSuccessStatusCode();
        var fromHttp = await ApiHarness.ReadAsync<RoomClosedEvent>(response, Token);

        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(Token);
        timeout.CancelAfter(TimeSpan.FromSeconds(15));
        var fromHub = await closed.Task.WaitAsync(timeout.Token);
        Assert.Equal(fromHttp.ClosedAt, fromHub.ClosedAt);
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

    private static async Task<RoomHistory> HistoryAsync(HttpClient client, string code)
    {
        using var response = await ApiHarness.GetHistoryAsync(client, code, Token);
        response.EnsureSuccessStatusCode();
        return JsonSerializer.Deserialize<RoomHistory>(
            await response.Content.ReadAsStringAsync(Token), ApiHarness.Json)!;
    }
}
