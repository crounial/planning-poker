using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;

namespace PlanningPoker.Infrastructure.Persistence;

/// <summary>Recognizes SQL Server unique index / constraint violations by index name.</summary>
public static class UniqueViolations
{
    public const string RoomCodeIndex = "IX_Rooms_Code";
    public const string ParticipantUserIndex = "IX_Participants_RoomId_UserId";
    public const string FacilitatorIndex = "IX_Participants_RoomId_Facilitator";
    public const string UserGitHubIdIndex = "IX_Users_GitHubUserId";

    // 2601: duplicate key in a unique index. 2627: duplicate key in a unique constraint.
    public static bool IsViolationOf(DbUpdateException exception, string indexName)
    {
        ArgumentNullException.ThrowIfNull(exception);
        ArgumentException.ThrowIfNullOrEmpty(indexName);

        return exception.InnerException is SqlException { Number: 2601 or 2627 } sql
            && sql.Message.Contains(indexName, StringComparison.Ordinal);
    }
}
