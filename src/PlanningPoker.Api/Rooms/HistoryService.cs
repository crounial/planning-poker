using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.EntityFrameworkCore;
using PlanningPoker.Domain.Export;
using PlanningPoker.Domain.Rooms;
using PlanningPoker.Domain.Voting;
using PlanningPoker.Infrastructure.Persistence;

namespace PlanningPoker.Api.Rooms;

/// <summary>
/// Builds the in-room history and the facilitator export. Every story and every past round is included;
/// nothing is expired or removed.
/// </summary>
internal sealed class HistoryService(PlanningPokerDbContext db)
{
    internal static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web)
    {
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter(allowIntegerValues: false) },
    };

    private static readonly UTF8Encoding _csvEncoding = new(encoderShouldEmitUTF8Identifier: true);

    private static readonly string[] _csvHeaders =
    [
        "RoomCode",
        "RoomName",
        "RoomStatus",
        "RoomCreatedAt",
        "RoomClosedAt",
        "StoryTitle",
        "StoryKey",
        "StoryUrl",
        "StoryDescription",
        "StoryStatus",
        "SortOrder",
        "FinalEstimate",
        "StoryCreatedAt",
        "EstimatedAt",
        "Round",
        "Revealed",
        "RevealedAt",
        "RoundEstimate",
        "Consensus",
        "Average",
        "Median",
        "VoteCount",
        "Participant",
        "Login",
        "Role",
        "Card",
        "SubmittedAt",
    ];

    public async Task<RoomHistory> BuildAsync(Room room, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(room);

        var stories = await db.Stories
            .AsNoTracking()
            .Where(s => s.RoomId == room.Id)
            .OrderBy(s => s.SortOrder)
            .ThenBy(s => s.CreatedAt)
            .ToListAsync(cancellationToken);
        var storyIds = stories.Select(s => s.Id).ToList();
        var votes = await db.Votes
            .AsNoTracking()
            .Where(v => storyIds.Contains(v.StoryId))
            .Select(v => new
            {
                v.StoryId,
                v.Round,
                v.ParticipantId,
                DisplayName = v.Participant.DisplayName,
                Role = v.Participant.Role,
                Login = v.Participant.User == null ? null : v.Participant.User.Login,
                v.CardLabel,
                v.SubmittedAt,
            })
            .ToListAsync(cancellationToken);

        var byStory = votes
            .GroupBy(v => v.StoryId)
            .ToDictionary(g => g.Key, g => g.ToList());
        var deck = Decks.For(room);
        var customDeck = room.CustomDeckJson is null
            ? null
            : JsonSerializer.Deserialize<List<string>>(room.CustomDeckJson);

        var historyStories = new List<HistoryStory>(stories.Count);
        foreach (var story in stories)
        {
            byStory.TryGetValue(story.Id, out var storyVotes);
            storyVotes ??= [];
            var rounds = new List<HistoryRound>();
            for (var round = 1; round <= Math.Max(1, story.CurrentRound); round++)
            {
                var revealed = round < story.CurrentRound
                    || (round == story.CurrentRound && story.Status == StoryStatus.Revealed);
                var roundVotes = storyVotes
                    .Where(v => v.Round == round)
                    .OrderBy(v => v.SubmittedAt)
                    .ThenBy(v => v.DisplayName, StringComparer.OrdinalIgnoreCase)
                    .ToList();
                VoteStats? stats = null;
                string? estimate = null;
                DateTimeOffset? revealedAt = null;
                if (revealed && roundVotes.Count > 0)
                {
                    stats = VoteStats.Compute(deck, [.. roundVotes.Select(v => v.CardLabel)]);
                    estimate = stats.ConsensusCard is { } label && Decks.Find(deck, label)?.Value is not null
                        ? label
                        : null;
                    if (round == story.CurrentRound && story.Status == StoryStatus.Revealed)
                    {
                        estimate = story.FinalEstimate;
                        revealedAt = story.EstimatedAt;
                    }
                }

                rounds.Add(new HistoryRound(
                    round,
                    revealed,
                    revealedAt,
                    estimate,
                    stats,
                    [
                        .. roundVotes.Select(v => new HistoryVote(
                            v.ParticipantId,
                            v.DisplayName,
                            v.Role,
                            revealed ? v.CardLabel : null,
                            v.SubmittedAt,
                            v.Login)),
                    ]));
            }

            historyStories.Add(new HistoryStory(
                story.Id,
                story.Title,
                story.Description,
                story.Status,
                story.SortOrder,
                story.CurrentRound,
                story.FinalEstimate,
                story.CreatedAt,
                story.EstimatedAt,
                rounds,
                story.ExternalKey,
                story.ExternalUrl));
        }

        return new RoomHistory(
            new HistoryRoomInfo(
                room.Code,
                room.Name,
                room.DeckKind,
                customDeck,
                [.. deck.Select(c => c.Label)],
                room.Status,
                room.CreatedAt,
                room.ClosedAt),
            historyStories,
            await FacilitatorChangesAsync(room, cancellationToken));
    }

    /// <summary>Every facilitator change of the room, oldest first, with the participants' names.</summary>
    private async Task<IReadOnlyList<FacilitatorActivityInfo>> FacilitatorChangesAsync(Room room, CancellationToken cancellationToken)
    {
        var changes = await db.FacilitatorChanges
            .AsNoTracking()
            .Where(c => c.RoomId == room.Id)
            .OrderBy(c => c.At)
            .ThenBy(c => c.Id)
            .ToListAsync(cancellationToken);
        var names = await db.Participants
            .AsNoTracking()
            .Where(p => p.RoomId == room.Id)
            .ToDictionaryAsync(p => p.Id, p => p.DisplayName, cancellationToken);
        return [.. changes.Select(c => RoomService.DescribeChange(c, names))];
    }

    public static byte[] ToJson(RoomHistory history)
    {
        ArgumentNullException.ThrowIfNull(history);
        return JsonSerializer.SerializeToUtf8Bytes(history, JsonOptions);
    }

    public static byte[] ToCsv(RoomHistory history)
    {
        ArgumentNullException.ThrowIfNull(history);
        var body = new StringBuilder();
        body.Append(CsvText.Line(_csvHeaders));
        body.Append("\r\n");
        foreach (var story in history.Stories)
        {
            if (story.Rounds.Count == 0)
            {
                AppendRow(body, history.Room, story, round: null, vote: null);
                continue;
            }

            foreach (var round in story.Rounds)
            {
                if (round.Votes.Count == 0)
                {
                    AppendRow(body, history.Room, story, round, vote: null);
                    continue;
                }

                foreach (var vote in round.Votes)
                {
                    AppendRow(body, history.Room, story, round, vote);
                }
            }
        }

        var payload = _csvEncoding.GetBytes(body.ToString());
        var preamble = _csvEncoding.GetPreamble();
        var bytes = new byte[preamble.Length + payload.Length];
        preamble.CopyTo(bytes, 0);
        payload.CopyTo(bytes, preamble.Length);
        return bytes;
    }

    public static string FileName(string code, string extension)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(code);
        ArgumentException.ThrowIfNullOrWhiteSpace(extension);
        return $"planning-poker-{code}.{extension}";
    }

    private static void AppendRow(
        StringBuilder body,
        HistoryRoomInfo room,
        HistoryStory story,
        HistoryRound? round,
        HistoryVote? vote)
    {
        body.Append(CsvText.Line(
            room.Code,
            room.Name,
            room.Status.ToString(),
            FormatTime(room.CreatedAt),
            FormatTime(room.ClosedAt),
            story.Title,
            story.ExternalKey,
            story.ExternalUrl,
            story.Description,
            story.Status.ToString(),
            story.SortOrder.ToString(CultureInfo.InvariantCulture),
            story.FinalEstimate,
            FormatTime(story.CreatedAt),
            FormatTime(story.EstimatedAt),
            round?.Round.ToString(CultureInfo.InvariantCulture),
            round is null ? null : (round.Revealed ? "Yes" : "No"),
            FormatTime(round?.RevealedAt),
            round?.FinalEstimate,
            round?.Stats?.Consensus.ToString(),
            FormatDecimal(round?.Stats?.Average),
            FormatDecimal(round?.Stats?.Median),
            (round?.Stats?.Count ?? round?.Votes.Count)?.ToString(CultureInfo.InvariantCulture)
                ?? (vote is null ? "0" : "1"),
            vote?.DisplayName,
            vote?.Login,
            vote?.Role.ToString(),
            vote?.Card,
            FormatTime(vote?.SubmittedAt)));
        body.Append("\r\n");
    }

    private static string? FormatTime(DateTimeOffset? value) =>
        value?.ToUniversalTime().ToString("o", CultureInfo.InvariantCulture);

    private static string? FormatDecimal(decimal? value) =>
        value?.ToString("0.##", CultureInfo.InvariantCulture);
}
