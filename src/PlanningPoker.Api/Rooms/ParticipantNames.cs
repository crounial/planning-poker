using PlanningPoker.Domain.Users;

namespace PlanningPoker.Api.Rooms;

/// <summary>What a room calls a person: their GitHub name, else their login, cut to the column.</summary>
internal static class ParticipantNames
{
    public static string For(User user)
    {
        ArgumentNullException.ThrowIfNull(user);
        var name = new string([.. user.DisplayName.Where(c => !char.IsControl(c))]).Trim();
        if (name.Length == 0)
        {
            name = user.Login;
        }

        return name.Length > RoomRequestValidation.MaxDisplayNameLength
            ? name[..RoomRequestValidation.MaxDisplayNameLength]
            : name;
    }
}
