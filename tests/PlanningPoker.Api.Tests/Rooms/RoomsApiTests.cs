using System.Net;
using System.Text;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using PlanningPoker.Api.Rooms;
using PlanningPoker.Api.Tests.Persistence;
using PlanningPoker.Domain.Rooms;

namespace PlanningPoker.Api.Tests.Rooms;

[Collection(SqlServerCollectionDefinition.Name)]
public sealed class RoomsApiTests(SqlServerFixture sql)
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    // ---------------------------------------------------------------- create

    [Fact]
    public async Task Create_returns_201_with_code_and_facilitator_token_and_sets_an_http_only_cookie()
    {
        await using var api = await ApiHarness.StartAsync(sql);
        using var client = api.CreateClient();

        using var response = await ApiHarness.CreateRoomAsync(client, cancellationToken: Token);

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var session = await ApiHarness.ReadAsync<ParticipantSessionResponse>(response, Token);
        Assert.True(JoinCode.IsWellFormed(session.Code), session.Code);
        Assert.Equal("Ada", session.DisplayName);
        Assert.Equal(ParticipantRole.Facilitator, session.Role);
        Assert.Equal(43, session.Token.Length);
        Assert.Equal($"/api/rooms/{session.Code}", response.Headers.Location?.OriginalString);
        Assert.Contains("no-store", response.Headers.CacheControl?.ToString(), StringComparison.Ordinal);

        var cookie = Assert.Single(response.Headers.GetValues("Set-Cookie"));
        Assert.StartsWith($"pp_{session.Code}={session.Token}", cookie, StringComparison.Ordinal);
        Assert.Contains("httponly", cookie, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("samesite=lax", cookie, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("path=/", cookie, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("max-age=2592000", cookie, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("secure", cookie.Replace("samesite", string.Empty, StringComparison.OrdinalIgnoreCase), StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task Cookie_is_secure_when_the_request_is_https()
    {
        await using var api = await ApiHarness.StartAsync(sql);
        using var client = api.CreateClient(baseAddress: new Uri("https://localhost"));

        using var response = await ApiHarness.CreateRoomAsync(client, cancellationToken: Token);

        var cookie = Assert.Single(response.Headers.GetValues("Set-Cookie"));
        Assert.Contains("; secure", cookie, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("httponly", cookie, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task Create_stores_the_room_and_facilitator_with_only_a_hash_of_the_token()
    {
        await using var api = await ApiHarness.StartAsync(sql);
        using var client = api.CreateClient();

        var session = await ApiHarness.NewRoomAsync(
            client,
            new { name = "  Sprint planning  ", displayName = " Ada ", passphrase = "open sesame", timerSecondsDefault = 90 },
            Token);

        await using var db = api.CreateDbContext();
        var room = await db.Rooms.Include(r => r.Participants).SingleAsync(Token);
        var facilitator = Assert.Single(room.Participants);
        Assert.Equal(session.Code, room.Code);
        Assert.Equal("Sprint planning", room.Name);
        Assert.Equal(DeckKind.Fibonacci, room.DeckKind);
        Assert.Equal(90, room.TimerSecondsDefault);
        Assert.Equal(RoomStatus.Open, room.Status);
        Assert.Equal(facilitator.Id, room.FacilitatorParticipantId);
        Assert.Equal(session.ParticipantId, facilitator.Id);
        Assert.Equal("Ada", facilitator.DisplayName);
        Assert.Equal(ParticipantRole.Facilitator, facilitator.Role);

        Assert.Equal(ParticipantToken.Hash(session.Token), facilitator.TokenHash);
        Assert.NotEqual(session.Token, facilitator.TokenHash);

        Assert.StartsWith("pbkdf2-sha256$", room.PassphraseHash, StringComparison.Ordinal);
        Assert.DoesNotContain("open sesame", room.PassphraseHash, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Each_room_gets_its_own_code_and_token()
    {
        await using var api = await ApiHarness.StartAsync(sql);
        using var client = api.CreateClient();

        var first = await ApiHarness.NewRoomAsync(client, cancellationToken: Token);
        var second = await ApiHarness.NewRoomAsync(client, cancellationToken: Token);

        Assert.NotEqual(first.Code, second.Code);
        Assert.NotEqual(first.Token, second.Token);
    }

    public static TheoryData<string, string> InvalidCreateBodies => new()
    {
        { """{"displayName":"Ada"}""", "Name" },
        { """{"name":"   ","displayName":"Ada"}""", "Name" },
        { """{"name":"Room"}""", "DisplayName" },
        { """{"name":"Room","displayName":""}""", "DisplayName" },
        { $$"""{"name":"Room","displayName":"{{new string('x', 51)}}"}""", "DisplayName" },
        { $$"""{"name":"{{new string('x', 101)}}","displayName":"Ada"}""", "Name" },
        { """{"name":"Room","displayName":"Ada","passphrase":"abc"}""", "Passphrase" },
        { """{"name":"Room","displayName":"Ada","timerSecondsDefault":-1}""", "TimerSecondsDefault" },
        { """{"name":"Room","displayName":"Ada","timerSecondsDefault":3601}""", "TimerSecondsDefault" },
        { """{"name":"Room","displayName":"Ada","deckKind":"Custom"}""", "CustomDeck" },
        { """{"name":"Room","displayName":"Ada","deckKind":"Custom","customDeck":["1"]}""", "CustomDeck" },
        { """{"name":"Room","displayName":"Ada","deckKind":"Custom","customDeck":["1","1"]}""", "CustomDeck" },
        { """{"name":"Room","displayName":"Ada","deckKind":"Custom","customDeck":["1",""]}""", "CustomDeck" },
        { """{"name":"Room","displayName":"Ada","deckKind":"Fibonacci","customDeck":["1","2"]}""", "CustomDeck" },
    };

    [Theory]
    [MemberData(nameof(InvalidCreateBodies))]
    public async Task Create_rejects_invalid_input_with_a_validation_problem(string json, string field)
    {
        await using var api = await ApiHarness.StartAsync(sql);
        using var client = api.CreateClient();
        using var content = new StringContent(json, Encoding.UTF8, "application/json");

        using var response = await client.PostAsync("/api/rooms", content, Token);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        var problem = JsonDocument.Parse(await response.Content.ReadAsStringAsync(Token)).RootElement;
        Assert.True(problem.GetProperty("errors").TryGetProperty(field, out _), $"expected an error for {field}");
        Assert.DoesNotContain(response.Headers, h => h.Key == "Set-Cookie");
        await using var db = api.CreateDbContext();
        Assert.Equal(0, await db.Rooms.CountAsync(Token));
    }

    [Fact]
    public async Task Create_rejects_a_missing_body_and_unknown_deck_kinds()
    {
        await using var api = await ApiHarness.StartAsync(sql);
        using var client = api.CreateClient();

        using var empty = await client.PostAsync("/api/rooms", content: null, Token);
        Assert.Equal(HttpStatusCode.BadRequest, empty.StatusCode);

        using var unknown = await client.PostAsync(
            "/api/rooms",
            new StringContent("""{"name":"R","displayName":"A","deckKind":"Tarot"}""", Encoding.UTF8, "application/json"),
            Token);
        Assert.Equal(HttpStatusCode.BadRequest, unknown.StatusCode);

        using var numeric = await client.PostAsync(
            "/api/rooms",
            new StringContent("""{"name":"R","displayName":"A","deckKind":1}""", Encoding.UTF8, "application/json"),
            Token);
        Assert.Equal(HttpStatusCode.BadRequest, numeric.StatusCode);
    }

    [Fact]
    public async Task Custom_and_tshirt_decks_are_accepted_and_shown_in_the_snapshot()
    {
        await using var api = await ApiHarness.StartAsync(sql);
        using var client = api.CreateClient(handleCookies: true);

        var custom = await ApiHarness.NewRoomAsync(
            client,
            new { name = "Custom", displayName = "Ada", deckKind = "Custom", customDeck = new[] { " S ", "M", "L", "?" } },
            Token);

        var snapshot = await GetSnapshotAsync(client, custom.Code);

        Assert.Equal(DeckKind.Custom, snapshot.Room.DeckKind);
        Assert.Equal(["S", "M", "L", "?"], snapshot.Room.CustomDeck);

        var tshirt = await ApiHarness.NewRoomAsync(
            client, new { name = "Shirts", displayName = "Ada", deckKind = "TShirt" }, Token);
        var shirtSnapshot = await GetSnapshotAsync(client, tshirt.Code);
        Assert.Equal(DeckKind.TShirt, shirtSnapshot.Room.DeckKind);
        Assert.Null(shirtSnapshot.Room.CustomDeck);
    }

    // ------------------------------------------------------------------ join

    [Fact]
    public async Task Join_adds_a_voter_issues_a_token_and_cookie_and_appears_in_the_snapshot()
    {
        await using var api = await ApiHarness.StartAsync(sql);
        using var facilitatorClient = api.CreateClient(handleCookies: true);
        var room = await ApiHarness.NewRoomAsync(facilitatorClient, cancellationToken: Token);

        using var guest = api.CreateClient(handleCookies: true);
        using var response = await ApiHarness.JoinAsync(guest, room.Code, new { displayName = " Grace " }, Token);

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var session = await ApiHarness.ReadAsync<ParticipantSessionResponse>(response, Token);
        Assert.Equal(room.Code, session.Code);
        Assert.Equal("Grace", session.DisplayName);
        Assert.Equal(ParticipantRole.Voter, session.Role);
        Assert.NotEqual(room.Token, session.Token);
        var cookie = Assert.Single(response.Headers.GetValues("Set-Cookie"));
        Assert.StartsWith($"pp_{room.Code}={session.Token}", cookie, StringComparison.Ordinal);
        Assert.Contains("httponly", cookie, StringComparison.OrdinalIgnoreCase);

        var snapshot = await GetSnapshotAsync(guest, room.Code);
        Assert.Equal(session.ParticipantId, snapshot.You.ParticipantId);
        Assert.Equal(ParticipantRole.Voter, snapshot.You.Role);
        Assert.Equal(["Ada", "Grace"], snapshot.Participants.Select(p => p.DisplayName));
        Assert.Equal(
            [ParticipantRole.Facilitator, ParticipantRole.Voter],
            snapshot.Participants.Select(p => p.Role));

        // The facilitator sees the new participant too.
        var facilitatorSnapshot = await GetSnapshotAsync(facilitatorClient, room.Code);
        Assert.Equal(2, facilitatorSnapshot.Participants.Count);
        Assert.Equal(ParticipantRole.Facilitator, facilitatorSnapshot.You.Role);

        await using var db = api.CreateDbContext();
        var stored = await db.Participants.SingleAsync(p => p.Id == session.ParticipantId, Token);
        Assert.Equal(ParticipantToken.Hash(session.Token), stored.TokenHash);
    }

    [Fact]
    public async Task Join_as_observer_is_allowed()
    {
        await using var api = await ApiHarness.StartAsync(sql);
        using var client = api.CreateClient();
        var room = await ApiHarness.NewRoomAsync(client, cancellationToken: Token);

        using var response = await ApiHarness.JoinAsync(
            client, room.Code, new { displayName = "Watcher", role = "Observer" }, Token);

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        Assert.Equal(ParticipantRole.Observer, (await ApiHarness.ReadAsync<ParticipantSessionResponse>(response, Token)).Role);
    }

    [Fact]
    public async Task Join_cannot_claim_the_facilitator_role()
    {
        await using var api = await ApiHarness.StartAsync(sql);
        using var client = api.CreateClient();
        var room = await ApiHarness.NewRoomAsync(client, cancellationToken: Token);

        using var response = await ApiHarness.JoinAsync(
            client, room.Code, new { displayName = "Sneaky", role = "Facilitator" }, Token);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        await using var db = api.CreateDbContext();
        Assert.Equal(1, await db.Participants.CountAsync(Token));
    }

    [Fact]
    public async Task Join_with_an_unknown_code_is_404_problem_details()
    {
        await using var api = await ApiHarness.StartAsync(sql);
        using var client = api.CreateClient();

        using var unknown = await ApiHarness.JoinAsync(client, "ZZZZZZ", new { displayName = "Ada" }, Token);
        using var malformed = await ApiHarness.JoinAsync(client, "nope", new { displayName = "Ada" }, Token);

        Assert.Equal(HttpStatusCode.NotFound, unknown.StatusCode);
        Assert.Equal("application/problem+json", unknown.Content.Headers.ContentType?.MediaType);
        Assert.Equal(HttpStatusCode.NotFound, malformed.StatusCode);
    }

    [Fact]
    public async Task Join_with_a_name_already_in_the_room_is_409_ignoring_case_and_whitespace()
    {
        await using var api = await ApiHarness.StartAsync(sql);
        using var client = api.CreateClient();
        var room = await ApiHarness.NewRoomAsync(client, cancellationToken: Token);

        using var sameCase = await ApiHarness.JoinAsync(client, room.Code, new { displayName = "Ada" }, Token);
        using var otherCase = await ApiHarness.JoinAsync(client, room.Code, new { displayName = "  aDA " }, Token);

        Assert.Equal(HttpStatusCode.Conflict, sameCase.StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, otherCase.StatusCode);
        Assert.DoesNotContain(sameCase.Headers, h => h.Key == "Set-Cookie");
        await using var db = api.CreateDbContext();
        Assert.Equal(1, await db.Participants.CountAsync(Token));
    }

    [Fact]
    public async Task The_same_name_can_be_used_in_different_rooms()
    {
        await using var api = await ApiHarness.StartAsync(sql);
        using var client = api.CreateClient();

        var first = await ApiHarness.NewRoomAsync(client, cancellationToken: Token);
        var second = await ApiHarness.NewRoomAsync(client, cancellationToken: Token);
        using var joinFirst = await ApiHarness.JoinAsync(client, first.Code, new { displayName = "Grace" }, Token);
        using var joinSecond = await ApiHarness.JoinAsync(client, second.Code, new { displayName = "Grace" }, Token);

        Assert.Equal(HttpStatusCode.Created, joinFirst.StatusCode);
        Assert.Equal(HttpStatusCode.Created, joinSecond.StatusCode);
    }

    [Fact]
    public async Task Simultaneous_joins_with_the_same_name_let_exactly_one_through()
    {
        await using var api = await ApiHarness.StartAsync(sql);
        using var client = api.CreateClient();
        var room = await ApiHarness.NewRoomAsync(client, cancellationToken: Token);

        var attempts = await Task.WhenAll(Enumerable.Range(0, 8).Select(async _ =>
        {
            using var own = api.CreateClient();
            using var response = await ApiHarness.JoinAsync(own, room.Code, new { displayName = "Grace" }, Token);
            return response.StatusCode;
        }));

        Assert.Equal(1, attempts.Count(s => s == HttpStatusCode.Created));
        Assert.Equal(7, attempts.Count(s => s == HttpStatusCode.Conflict));
        await using var db = api.CreateDbContext();
        Assert.Equal(1, await db.Participants.CountAsync(p => p.DisplayName == "Grace", Token));
    }

    [Fact]
    public async Task Room_codes_are_matched_ignoring_case_and_surrounding_whitespace()
    {
        await using var api = await ApiHarness.StartAsync(sql);
        using var client = api.CreateClient();
        var room = await ApiHarness.NewRoomAsync(client, cancellationToken: Token);

        using var response = await ApiHarness.JoinAsync(
            client, room.Code.ToLowerInvariant(), new { displayName = "Grace" }, Token);

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        Assert.Equal(room.Code, (await ApiHarness.ReadAsync<ParticipantSessionResponse>(response, Token)).Code);
    }

    [Fact]
    public async Task Rooms_with_a_passphrase_need_it_to_join()
    {
        await using var api = await ApiHarness.StartAsync(sql);
        using var client = api.CreateClient();
        var room = await ApiHarness.NewRoomAsync(
            client, new { name = "Private", displayName = "Ada", passphrase = "open sesame" }, Token);

        using var missing = await ApiHarness.JoinAsync(client, room.Code, new { displayName = "G1" }, Token);
        using var wrong = await ApiHarness.JoinAsync(
            client, room.Code, new { displayName = "G2", passphrase = "Open sesame" }, Token);
        using var correct = await ApiHarness.JoinAsync(
            client, room.Code, new { displayName = "G3", passphrase = "open sesame" }, Token);

        Assert.Equal(HttpStatusCode.Forbidden, missing.StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, wrong.StatusCode);
        Assert.DoesNotContain(wrong.Headers, h => h.Key == "Set-Cookie");
        Assert.Equal(HttpStatusCode.Created, correct.StatusCode);
        await using var db = api.CreateDbContext();
        Assert.Equal(["Ada", "G3"], await db.Participants.OrderBy(p => p.DisplayName).Select(p => p.DisplayName).ToListAsync(Token));
    }

    [Fact]
    public async Task A_passphrase_sent_to_a_room_without_one_is_ignored()
    {
        await using var api = await ApiHarness.StartAsync(sql);
        using var client = api.CreateClient();
        var room = await ApiHarness.NewRoomAsync(client, cancellationToken: Token);

        using var response = await ApiHarness.JoinAsync(
            client, room.Code, new { displayName = "Grace", passphrase = "whatever" }, Token);

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
    }

    [Fact]
    public async Task Join_is_refused_when_the_room_is_closed()
    {
        await using var api = await ApiHarness.StartAsync(sql);
        using var client = api.CreateClient();
        var room = await ApiHarness.NewRoomAsync(client, cancellationToken: Token);
        await api.CloseRoomAsync(room.Code, Token);

        using var response = await ApiHarness.JoinAsync(client, room.Code, new { displayName = "Grace" }, Token);

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
    }

    [Theory]
    [InlineData("""{}""")]
    [InlineData("""{"displayName":""}""")]
    [InlineData("""{"displayName":"   "}""")]
    public async Task Join_requires_a_display_name(string json)
    {
        await using var api = await ApiHarness.StartAsync(sql);
        using var client = api.CreateClient();
        var room = await ApiHarness.NewRoomAsync(client, cancellationToken: Token);
        using var content = new StringContent(json, Encoding.UTF8, "application/json");

        using var response = await client.PostAsync($"/api/rooms/{room.Code}/join", content, Token);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    // -------------------------------------------------------------- snapshot

    [Fact]
    public async Task Snapshot_without_a_token_is_unauthorized()
    {
        await using var api = await ApiHarness.StartAsync(sql);
        using var creator = api.CreateClient();
        var room = await ApiHarness.NewRoomAsync(creator, cancellationToken: Token);

        using var stranger = api.CreateClient();
        using var response = await stranger.GetAsync($"/api/rooms/{room.Code}", Token);

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
        Assert.Equal("Bearer", Assert.Single(response.Headers.WwwAuthenticate).Scheme);
        Assert.DoesNotContain("Ada", await response.Content.ReadAsStringAsync(Token), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Snapshot_with_a_wrong_or_malformed_token_is_unauthorized()
    {
        await using var api = await ApiHarness.StartAsync(sql);
        using var creator = api.CreateClient();
        var room = await ApiHarness.NewRoomAsync(creator, cancellationToken: Token);
        using var client = api.CreateClient();

        foreach (var bad in new[] { "garbage", ParticipantToken.Create().Token, room.Token + "x", room.Token[..^1] })
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, $"/api/rooms/{room.Code}");
            request.Headers.Add("Cookie", $"pp_{room.Code}={bad}");
            using var response = await client.SendAsync(request, Token);
            Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        }

        using var emptyBearer = new HttpRequestMessage(HttpMethod.Get, $"/api/rooms/{room.Code}");
        emptyBearer.Headers.Add("Authorization", "Bearer ");
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.SendAsync(emptyBearer, Token)).StatusCode);
    }

    [Fact]
    public async Task A_token_for_one_room_does_not_open_another()
    {
        await using var api = await ApiHarness.StartAsync(sql);
        using var client = api.CreateClient();
        var roomA = await ApiHarness.NewRoomAsync(client, cancellationToken: Token);
        var roomB = await ApiHarness.NewRoomAsync(client, cancellationToken: Token);

        // Room A's token, presented as room B's cookie and as a Bearer header.
        using var asCookie = new HttpRequestMessage(HttpMethod.Get, $"/api/rooms/{roomB.Code}");
        asCookie.Headers.Add("Cookie", $"pp_{roomB.Code}={roomA.Token}");
        using var asBearer = new HttpRequestMessage(HttpMethod.Get, $"/api/rooms/{roomB.Code}");
        asBearer.Headers.Add("Authorization", $"Bearer {roomA.Token}");

        Assert.Equal(HttpStatusCode.Unauthorized, (await client.SendAsync(asCookie, Token)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.SendAsync(asBearer, Token)).StatusCode);
    }

    [Fact]
    public async Task Snapshot_of_an_unknown_room_is_404()
    {
        await using var api = await ApiHarness.StartAsync(sql);
        using var client = api.CreateClient();

        using var response = await client.GetAsync("/api/rooms/ZZZZZZ", Token);

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Fact]
    public async Task Snapshot_accepts_the_saved_token_as_a_bearer_header()
    {
        await using var api = await ApiHarness.StartAsync(sql);
        using var creator = api.CreateClient();
        var room = await ApiHarness.NewRoomAsync(creator, cancellationToken: Token);

        using var newDevice = api.CreateClient();
        using var request = new HttpRequestMessage(HttpMethod.Get, $"/api/rooms/{room.Code}");
        request.Headers.Add("Authorization", $"Bearer {room.Token}");
        using var response = await newDevice.SendAsync(request, Token);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var snapshot = await ApiHarness.ReadAsync<RoomSnapshot>(response, Token);
        Assert.Equal(ParticipantRole.Facilitator, snapshot.You.Role);
    }

    [Fact]
    public async Task Snapshot_contains_room_details_but_no_secrets()
    {
        await using var api = await ApiHarness.StartAsync(sql);
        using var client = api.CreateClient(handleCookies: true);
        var room = await ApiHarness.NewRoomAsync(
            client,
            new { name = "Private", displayName = "Ada", passphrase = "open sesame", timerSecondsDefault = 45 },
            Token);

        using var response = await client.GetAsync($"/api/rooms/{room.Code}", Token);
        var raw = await response.Content.ReadAsStringAsync(Token);
        var snapshot = JsonSerializer.Deserialize<RoomSnapshot>(raw, ApiHarness.Json)!;

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Contains("no-store", response.Headers.CacheControl?.ToString(), StringComparison.Ordinal);
        Assert.Equal(room.Code, snapshot.Room.Code);
        Assert.Equal("Private", snapshot.Room.Name);
        Assert.Equal(DeckKind.Fibonacci, snapshot.Room.DeckKind);
        Assert.Equal(45, snapshot.Room.TimerSecondsDefault);
        Assert.Equal(RoomStatus.Open, snapshot.Room.Status);
        Assert.True(snapshot.Room.HasPassphrase);
        Assert.Null(snapshot.Room.ClosedAt);
        var story = Assert.Single(snapshot.Stories);
        Assert.Equal("Story 1", story.Title);
        Assert.Equal(StoryStatus.Voting, story.Status);
        Assert.Equal(story.Id, snapshot.CurrentStoryId);
        Assert.Null(snapshot.Result);
        Assert.Equal(room.ParticipantId, snapshot.You.ParticipantId);

        Assert.DoesNotContain("open sesame", raw, StringComparison.Ordinal);
        Assert.DoesNotContain("pbkdf2", raw, StringComparison.Ordinal);
        Assert.DoesNotContain(room.Token, raw, StringComparison.Ordinal);
        Assert.DoesNotContain(ParticipantToken.Hash(room.Token), raw, StringComparison.Ordinal);
        Assert.DoesNotContain("hash", raw, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task Snapshot_lists_stories_in_order_without_votes()
    {
        await using var api = await ApiHarness.StartAsync(sql);
        using var client = api.CreateClient(handleCookies: true);
        var room = await ApiHarness.NewRoomAsync(client, cancellationToken: Token);
        await using (var db = api.CreateDbContext())
        {
            var roomId = (await db.Rooms.SingleAsync(Token)).Id;
            db.Stories.AddRange(
                new Story { Id = Guid.NewGuid(), RoomId = roomId, Title = "Second", SortOrder = 3, CreatedAt = DateTimeOffset.UtcNow },
                new Story { Id = Guid.NewGuid(), RoomId = roomId, Title = "First", SortOrder = 2, CreatedAt = DateTimeOffset.UtcNow });
            await db.SaveChangesAsync(Token);
        }

        var snapshot = await GetSnapshotAsync(client, room.Code);

        Assert.Equal(["Story 1", "First", "Second"], snapshot.Stories.Select(s => s.Title));
        Assert.All(snapshot.Stories.Skip(1), s => Assert.Equal(StoryStatus.Pending, s.Status));
    }

    // ------------------------------------------------- errors and OpenAPI

    [Fact]
    public async Task Database_failures_return_a_generic_problem_without_internals()
    {
        await using var api = await ApiHarness.StartAgainstMissingDatabaseAsync(sql);
        using var client = api.CreateClient();

        using var response = await ApiHarness.CreateRoomAsync(client, cancellationToken: Token);

        Assert.Equal(HttpStatusCode.InternalServerError, response.StatusCode);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
        var body = await response.Content.ReadAsStringAsync(Token);
        Assert.DoesNotContain("SqlException", body, StringComparison.Ordinal);
        Assert.DoesNotContain("Server=", body, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("   at ", body, StringComparison.Ordinal);
    }

    [Fact]
    public async Task OpenAPI_document_describes_the_room_endpoints_in_development()
    {
        await using var api = await ApiHarness.StartAsync(sql);
        using var client = api.CreateClient();

        using var response = await client.GetAsync("/openapi/v1.json", Token);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var doc = JsonDocument.Parse(await response.Content.ReadAsStringAsync(Token)).RootElement;
        var paths = doc.GetProperty("paths");
        Assert.True(paths.GetProperty("/api/rooms").TryGetProperty("post", out _));
        Assert.True(paths.GetProperty("/api/rooms/{code}/join").TryGetProperty("post", out _));
        Assert.True(paths.GetProperty("/api/rooms/{code}").TryGetProperty("get", out _));
        Assert.True(paths.GetProperty("/api/rooms/{code}/stories").TryGetProperty("post", out _));
        Assert.True(paths.GetProperty("/api/rooms/{code}/stories/order").TryGetProperty("put", out _));
        Assert.True(paths.GetProperty("/api/rooms/{code}/timer/start").TryGetProperty("post", out _));
        Assert.True(paths.GetProperty("/api/rooms/{code}/timer/pause").TryGetProperty("post", out _));
        Assert.True(paths.GetProperty("/api/rooms/{code}/timer/reset").TryGetProperty("post", out _));
        Assert.True(paths.GetProperty("/api/rooms/{code}/history").TryGetProperty("get", out _));
        Assert.True(paths.GetProperty("/api/rooms/{code}/export.json").TryGetProperty("get", out _));
        Assert.True(paths.GetProperty("/api/rooms/{code}/export.csv").TryGetProperty("get", out _));
        Assert.True(paths.GetProperty("/api/rooms/{code}/close").TryGetProperty("post", out _));
        Assert.True(paths.GetProperty("/api/health").TryGetProperty("get", out _));
    }

    [Fact]
    public async Task OpenAPI_document_is_not_served_in_production()
    {
        await using var api = await ApiHarness.StartAsync(sql, environment: "Production");
        using var client = api.CreateClient();

        using var response = await client.GetAsync("/openapi/v1.json", Token);

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    private static async Task<RoomSnapshot> GetSnapshotAsync(HttpClient client, string code)
    {
        using var response = await client.GetAsync($"/api/rooms/{code}", Token);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return await ApiHarness.ReadAsync<RoomSnapshot>(response, Token);
    }
}
