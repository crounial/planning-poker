using System.Globalization;
using System.Security.Claims;
using System.Text.Encodings.Web;
using Microsoft.AspNetCore.Authentication;
using Microsoft.Extensions.Options;
using PlanningPoker.Api.Rooms;

namespace PlanningPoker.Api.Realtime;

/// <summary>
/// Authenticates a hub connection with the same participant token the REST API uses: the room's HTTP-only
/// cookie (browsers) or <c>Authorization: Bearer</c> (other clients). The room comes from the <c>room</c> query
/// parameter. The token is deliberately <b>not</b> accepted from the query string, because URLs end up in logs.
/// </summary>
internal static class ParticipantTokenAuthentication
{
    public const string Scheme = "ParticipantToken";
    public const string HubPath = "/hubs/room";
    public const string RoomQueryParameter = "room";

    public const string RoomIdClaim = "pp:room-id";
    public const string ParticipantIdClaim = "pp:participant-id";

    public static (Guid RoomId, Guid ParticipantId) Identify(ClaimsPrincipal user)
    {
        ArgumentNullException.ThrowIfNull(user);
        return (
            Guid.Parse(user.FindFirstValue(RoomIdClaim)!, CultureInfo.InvariantCulture),
            Guid.Parse(user.FindFirstValue(ParticipantIdClaim)!, CultureInfo.InvariantCulture));
    }
}

internal sealed class ParticipantTokenHandler(
    IOptionsMonitor<AuthenticationSchemeOptions> options,
    ILoggerFactory logger,
    UrlEncoder encoder)
    : AuthenticationHandler<AuthenticationSchemeOptions>(options, logger, encoder)
{
    protected override async Task<AuthenticateResult> HandleAuthenticateAsync()
    {
        // Only hub requests carry a participant identity. Skipping everything else keeps REST untouched and means
        // this handler never needs the database for them.
        if (!Request.Path.StartsWithSegments(ParticipantTokenAuthentication.HubPath, StringComparison.OrdinalIgnoreCase))
        {
            return AuthenticateResult.NoResult();
        }

        var rooms = Context.RequestServices.GetRequiredService<RoomService>();
        var code = Request.Query[ParticipantTokenAuthentication.RoomQueryParameter].ToString();
        var room = await rooms.FindRoomAsync(code, Context.RequestAborted);
        if (room is null)
        {
            return AuthenticateResult.NoResult();
        }

        var token = ParticipantAuth.ReadToken(Request, room.Code);
        var participant = await rooms.AuthenticateAsync(room, token, Context.RequestAborted);
        if (participant is null)
        {
            return AuthenticateResult.NoResult();
        }

        var identity = new ClaimsIdentity(
            [
                new Claim(ParticipantTokenAuthentication.RoomIdClaim, room.Id.ToString(), ClaimValueTypes.String),
                new Claim(ParticipantTokenAuthentication.ParticipantIdClaim, participant.Id.ToString(), ClaimValueTypes.String),
                new Claim(ClaimTypes.Name, participant.DisplayName),
                new Claim(ClaimTypes.Role, participant.Role.ToString()),
            ],
            Scheme.Name);
        return AuthenticateResult.Success(new AuthenticationTicket(new ClaimsPrincipal(identity), Scheme.Name));
    }
}
