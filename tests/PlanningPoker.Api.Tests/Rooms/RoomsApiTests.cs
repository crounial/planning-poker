using System.Net;
using System.Text;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using PlanningPoker.Api.Rooms;
using PlanningPoker.Api.Tests.Persistence;
using PlanningPoker.Domain.Rooms;
using PlanningPoker.Domain.Users;

namespace PlanningPoker.Api.Tests.Rooms;

[Collection(SqlServerCollectionDefinition.Name)]
public sealed class RoomsApiTests(SqlServerFixture sql)
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    // ---------------------------------------------------------------- create

    [Fact]
    public async Task Create_returns_201_with_the_code_and_the_callers_github_name_and_sets_no_cookie()
    {
        await using var api = await ApiHarness.StartAsync(sql);
        using var client = api.CreateUser("Ada Lovelace");

        using var response = await ApiHarness.CreateRoomAsync(client, cancellationToken: Token);

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var session = await ApiHarness.ReadAsync<ParticipantSessionResponse>(response, Token);
        Assert.True(JoinCode.IsWellFormed(session.Code), session.Code);
        Assert.Equal("Ada Lovelace", session.DisplayName);
        Assert.Equal(ParticipantRole.Facilitator, session.Role);
        Assert.Equal($"/api/rooms/{session.Code}", response.Headers.Location?.OriginalString);
        Assert.Contains("no-store", response.Headers.CacheControl?.ToString(), StringComparison.Ordinal);

        // Who you are is the sign-in session: there is nothing room-specific to remember, and nothing secret in the body.
        Assert.DoesNotContain(response.Headers, h => h.Key == "Set-Cookie");
        var raw = await response.Content.ReadAsStringAsync(Token);
        Assert.DoesNotContain("token", raw, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task Create_stores_the_room_the_facilitator_their_user_and_the_first_facilitator_entry()
    {
        await using var api = await ApiHarness.StartAsync(sql);
        using var client = api.CreateUser("Ada");

        var session = await ApiHarness.NewRoomAsync(
            client,
            new { name = "  Sprint planning  ", passphrase = "open sesame", timerSecondsDefault = 90 },
            Token);

        await using var db = api.CreateDbContext();
        var room = await db.Rooms.Include(r => r.Participants).SingleAsync(Token);
        var user = await db.Users.SingleAsync(Token);
        var facilitator = Assert.Single(room.Participants);
        Assert.Equal(session.Code, room.Code);
        Assert.Equal("Sprint planning", room.Name);
        Assert.Equal(DeckKind.Fibonacci, room.DeckKind);
        Assert.Equal(90, room.TimerSecondsDefault);
        Assert.Equal(RoomStatus.Open, room.Status);
        Assert.Equal(facilitator.Id, room.FacilitatorParticipantId);
        Assert.Equal(user.Id, room.CreatedByUserId);
        Assert.False(room.IsArchived);
        Assert.Equal(session.ParticipantId, facilitator.Id);
        Assert.Equal(user.Id, facilitator.UserId);
        Assert.Equal("Ada", facilitator.DisplayName);
        Assert.Equal(ParticipantRole.Facilitator, facilitator.Role);

        var entry = await db.FacilitatorChanges.SingleAsync(Token);
        Assert.Equal(FacilitatorChangeKind.Created, entry.Kind);
        Assert.Equal(room.Id, entry.RoomId);
        Assert.Null(entry.FromParticipantId);
        Assert.Equal(facilitator.Id, entry.ToParticipantId);
        Assert.Equal(facilitator.Id, entry.ByParticipantId);

        Assert.StartsWith("pbkdf2-sha256$", room.PassphraseHash, StringComparison.Ordinal);
        Assert.DoesNotContain("open sesame", room.PassphraseHash, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Each_room_gets_its_own_code_and_participant()
    {
        await using var api = await ApiHarness.StartAsync(sql);
        using var client = api.CreateUser("Ada");

        var first = await ApiHarness.NewRoomAsync(client, cancellationToken: Token);
        var second = await ApiHarness.NewRoomAsync(client, cancellationToken: Token);

        Assert.NotEqual(first.Code, second.Code);
        Assert.NotEqual(first.ParticipantId, second.ParticipantId);
    }

    [Fact]
    public async Task The_display_name_is_the_github_name_else_the_login_and_fits_the_column()
    {
        await using var api = await ApiHarness.StartAsync(sql);
        api.GitHub!.EnsureUser("nameless", name: null);
        api.GitHub.EnsureUser("longname", new string('x', 120));
        using var nameless = api.CreateSignedInAs("nameless");
        using var longName = api.CreateSignedInAs("longname");

        var first = await ApiHarness.NewRoomAsync(nameless, cancellationToken: Token);
        var second = await ApiHarness.NewRoomAsync(longName, cancellationToken: Token);

        Assert.Equal("nameless", first.DisplayName);
        Assert.Equal(new string('x', 50), second.DisplayName);
    }

    public static TheoryData<string, string> InvalidCreateBodies => new()
    {
        { """{}""", "Name" },
        { """{"name":"   "}""", "Name" },
        { $$"""{"name":"{{new string('x', 101)}}"}""", "Name" },
        { """{"name":"Room","passphrase":"abc"}""", "Passphrase" },
        { """{"name":"Room","timerSecondsDefault":-1}""", "TimerSecondsDefault" },
        { """{"name":"Room","timerSecondsDefault":3601}""", "TimerSecondsDefault" },
        { """{"name":"Room","deckKind":"Custom"}""", "CustomDeck" },
        { """{"name":"Room","deckKind":"Custom","customDeck":["1"]}""", "CustomDeck" },
        { """{"name":"Room","deckKind":"Custom","customDeck":["1","1"]}""", "CustomDeck" },
        { """{"name":"Room","deckKind":"Custom","customDeck":["1",""]}""", "CustomDeck" },
        { """{"name":"Room","deckKind":"Fibonacci","customDeck":["1","2"]}""", "CustomDeck" },
    };

    [Theory]
    [MemberData(nameof(InvalidCreateBodies))]
    public async Task Create_rejects_invalid_input_with_a_validation_problem(string json, string field)
    {
        await using var api = await ApiHarness.StartAsync(sql);
        using var client = api.CreateUser("Ada");
        using var content = new StringContent(json, Encoding.UTF8, "application/json");

        using var response = await client.PostAsync("/api/rooms", content, Token);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        var problem = JsonDocument.Parse(await response.Content.ReadAsStringAsync(Token)).RootElement;
        Assert.True(problem.GetProperty("errors").TryGetProperty(field, out _), $"expected an error for {field}");
        await using var db = api.CreateDbContext();
        Assert.Equal(0, await db.Rooms.CountAsync(Token));
    }

    [Fact]
    public async Task Create_rejects_a_missing_body_and_unknown_deck_kinds()
    {
        await using var api = await ApiHarness.StartAsync(sql);
        using var client = api.CreateUser("Ada");

        using var empty = await client.PostAsync("/api/rooms", content: null, Token);
        Assert.Equal(HttpStatusCode.BadRequest, empty.StatusCode);

        using var unknown = await client.PostAsync(
            "/api/rooms",
            new StringContent("""{"name":"R","deckKind":"Tarot"}""", Encoding.UTF8, "application/json"),
            Token);
        Assert.Equal(HttpStatusCode.BadRequest, unknown.StatusCode);

        using var numeric = await client.PostAsync(
            "/api/rooms",
            new StringContent("""{"name":"R","deckKind":1}""", Encoding.UTF8, "application/json"),
            Token);
        Assert.Equal(HttpStatusCode.BadRequest, numeric.StatusCode);
    }

    [Fact]
    public async Task Custom_and_tshirt_decks_are_accepted_and_shown_in_the_snapshot()
    {
        await using var api = await ApiHarness.StartAsync(sql);
        using var client = api.CreateUser("Ada");

        var custom = await ApiHarness.NewRoomAsync(
            client,
            new { name = "Custom", deckKind = "Custom", customDeck = new[] { " S ", "M", "L", "?" } },
            Token);

        var snapshot = await GetSnapshotAsync(client, custom.Code);

        Assert.Equal(DeckKind.Custom, snapshot.Room.DeckKind);
        Assert.Equal(["S", "M", "L", "?"], snapshot.Room.CustomDeck);

        var tshirt = await ApiHarness.NewRoomAsync(client, new { name = "Shirts", deckKind = "TShirt" }, Token);
        var shirtSnapshot = await GetSnapshotAsync(client, tshirt.Code);
        Assert.Equal(DeckKind.TShirt, shirtSnapshot.Room.DeckKind);
        Assert.Null(shirtSnapshot.Room.CustomDeck);
    }

    // -------------------------------------------------------------- identity

    [Fact]
    public async Task Create_and_join_need_a_sign_in()
    {
        await using var api = await ApiHarness.StartAsync(sql);
        using var ada = api.CreateUser("Ada");
        var room = await ApiHarness.NewRoomAsync(ada, cancellationToken: Token);
        using var signedOut = api.CreateSignedOutClient();

        using var create = await ApiHarness.CreateRoomAsync(signedOut, cancellationToken: Token);
        using var join = await ApiHarness.JoinAsync(signedOut, room.Code, new { }, Token);

        foreach (var response in new[] { create, join })
        {
            Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
            Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
            var problem = JsonDocument.Parse(await response.Content.ReadAsStringAsync(Token)).RootElement;
            Assert.Equal(RoomAccess.SignInRequiredType, problem.GetProperty("type").GetString());
        }

        await using var db = api.CreateDbContext();
        Assert.Equal(1, await db.Rooms.CountAsync(Token));
        Assert.Equal(1, await db.Participants.CountAsync(Token));
    }

    [Fact]
    public async Task Calls_that_change_things_need_the_anti_forgery_token()
    {
        await using var api = await ApiHarness.StartAsync(sql);
        using var ada = api.CreateUser("Ada");
        var room = await ApiHarness.NewRoomAsync(ada, cancellationToken: Token);

        // The same signed-in cookies, but a request the browser app would not have made: no X-XSRF-TOKEN header.
        using var forged = new HttpRequestMessage(HttpMethod.Post, "/api/rooms")
        {
            Content = new StringContent("""{"name":"Forged"}""", Encoding.UTF8, "application/json"),
        };
        forged.Headers.Add("Cookie", ada.CookieHeader);
        using var bare = api.CreateClient();
        using var response = await bare.SendAsync(forged, Token);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        await using var db = api.CreateDbContext();
        Assert.Equal(1, await db.Rooms.CountAsync(Token));
        Assert.NotNull(room);
    }

    [Theory]
    [InlineData("POST", "/api/rooms")]
    [InlineData("POST", "/api/rooms/{code}/join")]
    [InlineData("POST", "/api/rooms/{code}/facilitator")]
    [InlineData("PUT", "/api/rooms/{code}/deck")]
    [InlineData("POST", "/api/rooms/{code}/close")]
    [InlineData("POST", "/api/rooms/{code}/stories")]
    [InlineData("PATCH", "/api/rooms/{code}/stories/{id}")]
    [InlineData("DELETE", "/api/rooms/{code}/stories/{id}")]
    [InlineData("PUT", "/api/rooms/{code}/stories/order")]
    [InlineData("POST", "/api/rooms/{code}/stories/{id}/select")]
    [InlineData("POST", "/api/rooms/{code}/stories/{id}/skip")]
    [InlineData("POST", "/api/rooms/{code}/timer/start")]
    [InlineData("POST", "/api/rooms/{code}/timer/pause")]
    [InlineData("POST", "/api/rooms/{code}/timer/reset")]
    [InlineData("POST", "/api/rooms/{code}/votes")]
    [InlineData("POST", "/api/rooms/{code}/reveal")]
    [InlineData("POST", "/api/rooms/{code}/revote")]
    [InlineData("POST", "/api/rooms/{code}/clear-votes")]
    [InlineData("POST", "/api/auth/logout")]
    public async Task Every_unsafe_verb_is_refused_without_the_anti_forgery_header(string method, string template)
    {
        await using var api = await ApiHarness.StartAsync(sql);
        using var ada = api.CreateUser("Ada");
        var room = await ApiHarness.NewRoomAsync(ada, cancellationToken: Token);
        var path = template.Replace("{code}", room.Code, StringComparison.Ordinal).Replace("{id}", Guid.NewGuid().ToString(), StringComparison.Ordinal);

        using var request = new HttpRequestMessage(new HttpMethod(method), path)
        {
            Content = new StringContent("{}", Encoding.UTF8, "application/json"),
        };
        request.Headers.Add("Cookie", ada.CookieHeader);
        using var bare = api.CreateClient();
        using var response = await bare.SendAsync(request, Token);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task Someone_removed_from_the_organization_is_refused_with_403()
    {
        await using var api = await ApiHarness.StartAsync(sql);
        using var ada = api.CreateUser("Ada");
        var room = await ApiHarness.NewRoomAsync(ada, cancellationToken: Token);
        await using (var db = api.CreateDbContext())
        {
            await db.Users.ExecuteUpdateAsync(s => s.SetProperty(u => u.MembershipState, MembershipState.Revoked), Token);
        }

        using var snapshot = await ada.GetAsync($"/api/rooms/{room.Code}", Token);
        using var create = await ApiHarness.CreateRoomAsync(ada, cancellationToken: Token);
        using var join = await ApiHarness.JoinAsync(ada, room.Code, new { }, Token);

        foreach (var response in new[] { snapshot, create, join })
        {
            Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
            var problem = JsonDocument.Parse(await response.Content.ReadAsStringAsync(Token)).RootElement;
            Assert.Equal("urn:planning-poker:not-an-org-member", problem.GetProperty("type").GetString());
        }
    }

    // ------------------------------------------------------------------ join

    [Fact]
    public async Task Join_adds_a_voter_with_their_github_name_login_and_avatar()
    {
        await using var api = await ApiHarness.StartAsync(sql);
        using var facilitatorClient = api.CreateUser("Ada");
        var room = await ApiHarness.NewRoomAsync(facilitatorClient, cancellationToken: Token);

        using var guest = api.CreateUser("Grace");
        using var response = await ApiHarness.JoinAsync(guest, room.Code, new { }, Token);

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        Assert.DoesNotContain(response.Headers, h => h.Key == "Set-Cookie");
        var session = await ApiHarness.ReadAsync<ParticipantSessionResponse>(response, Token);
        Assert.Equal(room.Code, session.Code);
        Assert.Equal("Grace", session.DisplayName);
        Assert.Equal(ParticipantRole.Voter, session.Role);

        var snapshot = await GetSnapshotAsync(guest, room.Code);
        Assert.Equal(session.ParticipantId, snapshot.You.ParticipantId);
        Assert.Equal("grace", snapshot.You.Login);
        Assert.Equal(ParticipantRole.Voter, snapshot.You.Role);
        Assert.Equal(["Ada", "Grace"], snapshot.Participants.Select(p => p.DisplayName));
        Assert.Equal(["ada", "grace"], snapshot.Participants.Select(p => p.Login));
        Assert.All(snapshot.Participants, p => Assert.StartsWith("https://avatars.githubusercontent.com/u/", p.AvatarUrl, StringComparison.Ordinal));
        Assert.Equal(
            [ParticipantRole.Facilitator, ParticipantRole.Voter],
            snapshot.Participants.Select(p => p.Role));

        var facilitatorSnapshot = await GetSnapshotAsync(facilitatorClient, room.Code);
        Assert.Equal(2, facilitatorSnapshot.Participants.Count);
        Assert.Equal(ParticipantRole.Facilitator, facilitatorSnapshot.You.Role);

        await using var db = api.CreateDbContext();
        var stored = await db.Participants.Include(p => p.User).SingleAsync(p => p.Id == session.ParticipantId, Token);
        Assert.Equal("grace", stored.User!.Login);
    }

    [Fact]
    public async Task Joining_again_is_the_same_participant_keeps_their_role_and_needs_no_passphrase()
    {
        await using var api = await ApiHarness.StartAsync(sql);
        using var ada = api.CreateUser("Ada");
        var room = await ApiHarness.NewRoomAsync(ada, new { name = "Private", passphrase = "open sesame" }, Token);
        using var grace = api.CreateUser("Grace");
        using var first = await ApiHarness.JoinAsync(grace, room.Code, new { role = "Observer", passphrase = "open sesame" }, Token);
        var original = await ApiHarness.ReadAsync<ParticipantSessionResponse>(first, Token);

        // Another browser, the same account: no passphrase, and a different role in the request is ignored.
        using var elsewhere = api.CreateUser("Grace");
        using var again = await ApiHarness.JoinAsync(elsewhere, room.Code, new { role = "Voter" }, Token);

        Assert.Equal(HttpStatusCode.OK, again.StatusCode);
        var resumed = await ApiHarness.ReadAsync<ParticipantSessionResponse>(again, Token);
        Assert.Equal(original.ParticipantId, resumed.ParticipantId);
        Assert.Equal(ParticipantRole.Observer, resumed.Role);
        await using var db = api.CreateDbContext();
        Assert.Equal(2, await db.Participants.CountAsync(Token));
    }

    [Fact]
    public async Task Rejoining_refreshes_the_display_name_from_the_github_account()
    {
        await using var api = await ApiHarness.StartAsync(sql);
        using var ada = api.CreateUser("Ada");
        var room = await ApiHarness.NewRoomAsync(ada, cancellationToken: Token);
        using var grace = api.CreateUser("Grace");
        (await ApiHarness.JoinAsync(grace, room.Code, new { }, Token)).EnsureSuccessStatusCode();

        api.GitHub!["grace"].Name = "Grace Hopper";
        using var signedInAgain = api.CreateSignedInAs("grace");
        using var again = await ApiHarness.JoinAsync(signedInAgain, room.Code, new { }, Token);

        Assert.Equal(HttpStatusCode.OK, again.StatusCode);
        Assert.Equal("Grace Hopper", (await ApiHarness.ReadAsync<ParticipantSessionResponse>(again, Token)).DisplayName);
        Assert.Equal(["Ada", "Grace Hopper"], (await GetSnapshotAsync(ada, room.Code)).Participants.Select(p => p.DisplayName));
    }

    [Fact]
    public async Task Join_as_observer_is_allowed()
    {
        await using var api = await ApiHarness.StartAsync(sql);
        using var client = api.CreateUser("Ada");
        var room = await ApiHarness.NewRoomAsync(client, cancellationToken: Token);
        using var watcher = api.CreateUser("Watcher");

        using var response = await ApiHarness.JoinAsync(watcher, room.Code, new { role = "Observer" }, Token);

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        Assert.Equal(ParticipantRole.Observer, (await ApiHarness.ReadAsync<ParticipantSessionResponse>(response, Token)).Role);
    }

    [Fact]
    public async Task Join_without_a_body_is_a_voter()
    {
        await using var api = await ApiHarness.StartAsync(sql);
        using var client = api.CreateUser("Ada");
        var room = await ApiHarness.NewRoomAsync(client, cancellationToken: Token);
        using var guest = api.CreateUser("Grace");

        using var response = await guest.PostAsync($"/api/rooms/{room.Code}/join", content: null, Token);

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        Assert.Equal(ParticipantRole.Voter, (await ApiHarness.ReadAsync<ParticipantSessionResponse>(response, Token)).Role);
    }

    [Fact]
    public async Task Join_cannot_claim_the_facilitator_role()
    {
        await using var api = await ApiHarness.StartAsync(sql);
        using var client = api.CreateUser("Ada");
        var room = await ApiHarness.NewRoomAsync(client, cancellationToken: Token);
        using var sneaky = api.CreateUser("Sneaky");

        using var response = await ApiHarness.JoinAsync(sneaky, room.Code, new { role = "Facilitator" }, Token);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        await using var db = api.CreateDbContext();
        Assert.Equal(1, await db.Participants.CountAsync(Token));
    }

    [Fact]
    public async Task Join_with_an_unknown_code_is_404_problem_details()
    {
        await using var api = await ApiHarness.StartAsync(sql);
        using var client = api.CreateUser("Ada");

        using var unknown = await ApiHarness.JoinAsync(client, "ZZZZZZ", new { }, Token);
        using var malformed = await ApiHarness.JoinAsync(client, "nope", new { }, Token);

        Assert.Equal(HttpStatusCode.NotFound, unknown.StatusCode);
        Assert.Equal("application/problem+json", unknown.Content.Headers.ContentType?.MediaType);
        Assert.Equal(HttpStatusCode.NotFound, malformed.StatusCode);
    }

    [Fact]
    public async Task Two_people_with_the_same_display_name_can_share_a_room_and_are_told_apart_by_login()
    {
        await using var api = await ApiHarness.StartAsync(sql);
        api.GitHub!.EnsureUser("alex-one", "Alex");
        api.GitHub.EnsureUser("alex-two", "Alex");
        using var first = api.CreateSignedInAs("alex-one");
        using var second = api.CreateSignedInAs("alex-two");
        var room = await ApiHarness.NewRoomAsync(first, cancellationToken: Token);

        using var response = await ApiHarness.JoinAsync(second, room.Code, new { }, Token);

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var snapshot = await GetSnapshotAsync(second, room.Code);
        Assert.Equal(["Alex", "Alex"], snapshot.Participants.Select(p => p.DisplayName));
        Assert.Equal(["alex-one", "alex-two"], snapshot.Participants.Select(p => p.Login));
    }

    [Fact]
    public async Task Simultaneous_joins_by_the_same_person_make_exactly_one_participant()
    {
        await using var api = await ApiHarness.StartAsync(sql);
        using var client = api.CreateUser("Ada");
        var room = await ApiHarness.NewRoomAsync(client, cancellationToken: Token);

        var attempts = await Task.WhenAll(Enumerable.Range(0, 8).Select(async _ =>
        {
            using var tab = api.CreateSignedInAs("grace");
            using var response = await ApiHarness.JoinAsync(tab, room.Code, new { }, Token);
            return (response.StatusCode, (await ApiHarness.ReadAsync<ParticipantSessionResponse>(response, Token)).ParticipantId);
        }));

        Assert.All(attempts, a => Assert.True(a.StatusCode is HttpStatusCode.Created or HttpStatusCode.OK, a.StatusCode.ToString()));
        Assert.Single(attempts.Select(a => a.ParticipantId).Distinct());
        await using var db = api.CreateDbContext();
        Assert.Equal(1, await db.Participants.CountAsync(p => p.User!.Login == "grace", Token));
    }

    [Fact]
    public async Task The_same_person_can_be_in_many_rooms()
    {
        await using var api = await ApiHarness.StartAsync(sql);
        using var ada = api.CreateUser("Ada");
        using var grace = api.CreateUser("Grace");

        var first = await ApiHarness.NewRoomAsync(ada, cancellationToken: Token);
        var second = await ApiHarness.NewRoomAsync(ada, cancellationToken: Token);
        using var joinFirst = await ApiHarness.JoinAsync(grace, first.Code, new { }, Token);
        using var joinSecond = await ApiHarness.JoinAsync(grace, second.Code, new { }, Token);

        Assert.Equal(HttpStatusCode.Created, joinFirst.StatusCode);
        Assert.Equal(HttpStatusCode.Created, joinSecond.StatusCode);
    }

    [Fact]
    public async Task Room_codes_are_matched_ignoring_case_and_surrounding_whitespace()
    {
        await using var api = await ApiHarness.StartAsync(sql);
        using var client = api.CreateUser("Ada");
        var room = await ApiHarness.NewRoomAsync(client, cancellationToken: Token);
        using var grace = api.CreateUser("Grace");

        using var response = await ApiHarness.JoinAsync(grace, room.Code.ToLowerInvariant(), new { }, Token);

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        Assert.Equal(room.Code, (await ApiHarness.ReadAsync<ParticipantSessionResponse>(response, Token)).Code);
    }

    [Fact]
    public async Task Rooms_with_a_passphrase_need_it_to_join()
    {
        await using var api = await ApiHarness.StartAsync(sql);
        using var client = api.CreateUser("Ada");
        var room = await ApiHarness.NewRoomAsync(client, new { name = "Private", passphrase = "open sesame" }, Token);
        using var g1 = api.CreateUser("G1");
        using var g2 = api.CreateUser("G2");
        using var g3 = api.CreateUser("G3");

        using var missing = await ApiHarness.JoinAsync(g1, room.Code, new { }, Token);
        using var wrong = await ApiHarness.JoinAsync(g2, room.Code, new { passphrase = "Open sesame" }, Token);
        using var correct = await ApiHarness.JoinAsync(g3, room.Code, new { passphrase = "open sesame" }, Token);

        Assert.Equal(HttpStatusCode.Forbidden, missing.StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, wrong.StatusCode);
        Assert.Equal(HttpStatusCode.Created, correct.StatusCode);
        await using var db = api.CreateDbContext();
        Assert.Equal(["Ada", "G3"], await db.Participants.OrderBy(p => p.DisplayName).Select(p => p.DisplayName).ToListAsync(Token));
    }

    [Fact]
    public async Task A_passphrase_sent_to_a_room_without_one_is_ignored()
    {
        await using var api = await ApiHarness.StartAsync(sql);
        using var client = api.CreateUser("Ada");
        var room = await ApiHarness.NewRoomAsync(client, cancellationToken: Token);
        using var grace = api.CreateUser("Grace");

        using var response = await ApiHarness.JoinAsync(grace, room.Code, new { passphrase = "whatever" }, Token);

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
    }

    [Fact]
    public async Task A_closed_room_refuses_new_people_but_lets_those_inside_back_in()
    {
        await using var api = await ApiHarness.StartAsync(sql);
        using var client = api.CreateUser("Ada");
        var room = await ApiHarness.NewRoomAsync(client, cancellationToken: Token);
        using var grace = api.CreateUser("Grace");
        (await ApiHarness.JoinAsync(grace, room.Code, new { }, Token)).EnsureSuccessStatusCode();
        await api.CloseRoomAsync(room.Code, Token);
        using var late = api.CreateUser("Late");

        using var refused = await ApiHarness.JoinAsync(late, room.Code, new { }, Token);
        using var back = await ApiHarness.JoinAsync(grace, room.Code, new { }, Token);

        Assert.Equal(HttpStatusCode.Conflict, refused.StatusCode);
        Assert.Equal(HttpStatusCode.OK, back.StatusCode);
    }

    [Fact]
    public async Task A_room_from_before_sign_in_is_archived_and_nobody_can_join_or_read_it()
    {
        await using var api = await ApiHarness.StartAsync(sql);
        using var ada = api.CreateUser("Ada");
        var room = await ApiHarness.NewRoomAsync(ada, cancellationToken: Token);
        await using (var db = api.CreateDbContext())
        {
            // What the migration leaves behind for an old room: no creator, and participants with no user.
            await db.Rooms.ExecuteUpdateAsync(s => s.SetProperty(r => r.CreatedByUserId, (Guid?)null), Token);
            await db.Participants.ExecuteUpdateAsync(s => s.SetProperty(p => p.UserId, (Guid?)null), Token);
        }

        using var grace = api.CreateUser("Grace");
        using var join = await ApiHarness.JoinAsync(grace, room.Code, new { }, Token);
        using var snapshot = await ada.GetAsync($"/api/rooms/{room.Code}", Token);

        foreach (var response in new[] { join, snapshot })
        {
            Assert.Equal(HttpStatusCode.Gone, response.StatusCode);
            var problem = JsonDocument.Parse(await response.Content.ReadAsStringAsync(Token)).RootElement;
            Assert.Equal(RoomAccess.RoomArchivedType, problem.GetProperty("type").GetString());
            Assert.Equal("This room was created before sign-in with GitHub and is archived.", problem.GetProperty("detail").GetString());
        }
    }

    // -------------------------------------------------------------- snapshot

    [Fact]
    public async Task Snapshot_while_signed_out_is_unauthorized_and_reveals_nothing()
    {
        await using var api = await ApiHarness.StartAsync(sql);
        using var creator = api.CreateUser("Ada");
        var room = await ApiHarness.NewRoomAsync(creator, cancellationToken: Token);

        using var stranger = api.CreateSignedOutClient();
        using var response = await stranger.GetAsync($"/api/rooms/{room.Code}", Token);

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
        Assert.DoesNotContain("Ada", await response.Content.ReadAsStringAsync(Token), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Snapshot_for_someone_signed_in_but_not_in_the_room_is_forbidden()
    {
        await using var api = await ApiHarness.StartAsync(sql);
        using var creator = api.CreateUser("Ada");
        var room = await ApiHarness.NewRoomAsync(creator, cancellationToken: Token);
        using var stranger = api.CreateUser("Grace");

        using var response = await stranger.GetAsync($"/api/rooms/{room.Code}", Token);

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        Assert.DoesNotContain("Ada", await response.Content.ReadAsStringAsync(Token), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Being_in_one_room_does_not_open_another()
    {
        await using var api = await ApiHarness.StartAsync(sql);
        using var ada = api.CreateUser("Ada");
        using var grace = api.CreateUser("Grace");
        var roomA = await ApiHarness.NewRoomAsync(ada, cancellationToken: Token);
        var roomB = await ApiHarness.NewRoomAsync(grace, cancellationToken: Token);

        using var response = await ada.GetAsync($"/api/rooms/{roomB.Code}", Token);

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        Assert.NotEqual(roomA.Code, roomB.Code);
    }

    [Fact]
    public async Task Snapshot_of_an_unknown_room_is_404()
    {
        await using var api = await ApiHarness.StartAsync(sql);
        using var client = api.CreateUser("Ada");

        using var response = await client.GetAsync("/api/rooms/ZZZZZZ", Token);

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Fact]
    public async Task Old_participant_tokens_open_nothing()
    {
        await using var api = await ApiHarness.StartAsync(sql);
        using var creator = api.CreateUser("Ada");
        var room = await ApiHarness.NewRoomAsync(creator, cancellationToken: Token);

        using var bare = api.CreateSignedOutClient();
        using var asBearer = new HttpRequestMessage(HttpMethod.Get, $"/api/rooms/{room.Code}");
        asBearer.Headers.Add("Authorization", "Bearer abcdefghijklmnopqrstuvwxyzABCDEFGHIJKLMNOP1");
        using var asCookie = new HttpRequestMessage(HttpMethod.Get, $"/api/rooms/{room.Code}");
        asCookie.Headers.Add("Cookie", $"pp_{room.Code}=abcdefghijklmnopqrstuvwxyzABCDEFGHIJKLMNOP1");

        Assert.Equal(HttpStatusCode.Unauthorized, (await bare.SendAsync(asBearer, Token)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await bare.SendAsync(asCookie, Token)).StatusCode);
    }

    [Fact]
    public async Task Snapshot_contains_room_details_but_no_secrets()
    {
        await using var api = await ApiHarness.StartAsync(sql);
        using var client = api.CreateUser("Ada");
        var room = await ApiHarness.NewRoomAsync(
            client,
            new { name = "Private", passphrase = "open sesame", timerSecondsDefault = 45 },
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
        Assert.Equal(1, snapshot.FacilitatorRevision);
        var created = Assert.Single(snapshot.FacilitatorActivity);
        Assert.Equal(FacilitatorChangeKind.Created, created.Kind);

        Assert.DoesNotContain("open sesame", raw, StringComparison.Ordinal);
        Assert.DoesNotContain("pbkdf2", raw, StringComparison.Ordinal);
        Assert.DoesNotContain("hash", raw, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("token", raw, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task Snapshot_lists_stories_in_order_without_votes()
    {
        await using var api = await ApiHarness.StartAsync(sql);
        using var client = api.CreateUser("Ada");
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
        await using var api = await ApiHarness.StartAsync(sql, fakeGitHub: true);
        using var client = api.CreateUser("Ada");
        (await ApiHarness.CreateRoomAsync(client, cancellationToken: Token)).EnsureSuccessStatusCode();
        await api.TakeDatabaseOfflineAsync(Token);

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
        Assert.True(paths.GetProperty("/api/rooms/{code}/facilitator").TryGetProperty("post", out _));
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
