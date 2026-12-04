using System.Globalization;
using System.Security.Claims;
using System.Text.Encodings.Web;
using Microsoft.AspNetCore.Authentication;
using Microsoft.Extensions.Options;
using PlanningPoker.Api.Auth;
using PlanningPoker.Api.Rooms;

namespace PlanningPoker.Api.Realtime;

/// <summary>
/// Authenticates a hub connection with the GitHub sign-in session cookie (the same one the REST API uses). The
/// room comes from the <c>room</c> query parameter and the person must be a participant of it. Nothing secret is
/// accepted from the query string, because URLs end up in logs.
/// </summary>
internal static class RoomMemberAuthentication
{
    public const string Scheme = "RoomMember";
    public const string HubPath = "/hubs/room";
    public const string RoomQueryParameter = "room";

    public const string RoomIdClaim = "pp:room-id";
    public const string ParticipantIdClaim = "pp:participant-id";
    public const string UserIdClaim = "pp:user-id";

    public static (Guid RoomId, Guid ParticipantId, Guid UserId) Identify(ClaimsPrincipal user)
    {
        ArgumentNullException.ThrowIfNull(user);
        return (
            Guid.Parse(user.FindFirstValue(RoomIdClaim)!, CultureInfo.InvariantCulture),
            Guid.Parse(user.FindFirstValue(ParticipantIdClaim)!, CultureInfo.InvariantCulture),
            Guid.Parse(user.FindFirstValue(UserIdClaim)!, CultureInfo.InvariantCulture));
    }
}

internal sealed class RoomMemberHandler(
    IOptionsMonitor<AuthenticationSchemeOptions> options,
    ILoggerFactory logger,
    UrlEncoder encoder)
    : AuthenticationHandler<AuthenticationSchemeOptions>(options, logger, encoder)
{
    protected override async Task<AuthenticateResult> HandleAuthenticateAsync()
    {
        // Only hub requests carry a room identity. Skipping everything else keeps REST untouched and means this
        // handler never needs the database for them.
        if (!Request.Path.StartsWithSegments(RoomMemberAuthentication.HubPath, StringComparison.OrdinalIgnoreCase))
        {
            return AuthenticateResult.NoResult();
        }

        // Checked on every connect (and every reconnect), so a person removed from the organization cannot get back in.
        var session = await Context.RequestServices.GetRequiredService<SessionService>()
            .GetAsync(Context, Context.RequestAborted);
        if (session is not { Status: SessionStatus.Active, User: { } user })
        {
            return AuthenticateResult.NoResult();
        }

        var rooms = Context.RequestServices.GetRequiredService<RoomService>();
        var code = Request.Query[RoomMemberAuthentication.RoomQueryParameter].ToString();
        var room = await rooms.FindRoomAsync(code, Context.RequestAborted);
        if (room is null || room.IsArchived)
        {
            return AuthenticateResult.NoResult();
        }

        var participant = await rooms.FindParticipantAsync(room, user.Id, Context.RequestAborted);
        if (participant is null)
        {
            return AuthenticateResult.NoResult();
        }

        var identity = new ClaimsIdentity(
            [
                new Claim(RoomMemberAuthentication.RoomIdClaim, room.Id.ToString(), ClaimValueTypes.String),
                new Claim(RoomMemberAuthentication.ParticipantIdClaim, participant.Id.ToString(), ClaimValueTypes.String),
                new Claim(RoomMemberAuthentication.UserIdClaim, user.Id.ToString(), ClaimValueTypes.String),
                new Claim(ClaimTypes.Name, participant.DisplayName),
            ],
            Scheme.Name);
        return AuthenticateResult.Success(new AuthenticationTicket(new ClaimsPrincipal(identity), Scheme.Name));
    }
}
