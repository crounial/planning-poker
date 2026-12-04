#:package Microsoft.Data.SqlClient@6.1.7
// SqlClient 6.1.7 brings Pkcs 9.0.11, which has known vulnerabilities (NU1902, NU1903); a newer one wins.
#:package System.Security.Cryptography.Pkcs@10.0.15

// Gives the web app's managed identity access to the database, idempotently:
//
//   CREATE USER [<web app name>] FROM EXTERNAL PROVIDER      (only when the user is missing)
//   ALTER ROLE db_datareader / db_datawriter ADD MEMBER ...  (only when not yet a member)
//
// The app reads and writes tables and never changes the schema (the migrations bundle does that), so it gets no
// db_ddladmin. A system-assigned identity is named after its web app, so the principal name is the web app name.
//
// Run it as a Microsoft Entra identity that is the SQL server's administrator (or in its admin group):
//   az login
//   dotnet run infra/grant-sql-access.cs -- <server>.database.windows.net <database> <web-app-name>
//
// CREATE USER ... FROM EXTERNAL PROVIDER needs Azure SQL to look the identity up in Microsoft Entra ID. When a
// *person* runs it, that just works. When a *service principal* (such as the pipeline's) runs it, the SQL server's own
// identity needs the Directory Readers role or Graph permissions first (README). So: run this once yourself, and let
// the pipeline run it as a no-op check on every deploy.

using System.Text.RegularExpressions;
using Microsoft.Data.SqlClient;

if (args.Length != 3)
{
    Console.Error.WriteLine("Usage: dotnet run grant-sql-access.cs -- <server fqdn> <database> <principal name>");
    return 64;
}

var (server, database, principal) = (args[0], args[1], args[2]);
if (!Regex.IsMatch(server, @"^[a-z0-9][a-z0-9-]*\.database\.windows\.net$") ||
    !Regex.IsMatch(database, @"^[A-Za-z0-9_-]{1,128}$") ||
    !Regex.IsMatch(principal, @"^[A-Za-z0-9][A-Za-z0-9._-]{0,127}$"))
{
    Console.Error.WriteLine("An argument has an unexpected shape (server must be <name>.database.windows.net).");
    return 64;
}

// "Active Directory Default" tries the Azure CLI sign-in, which is what both `az login` and the pipeline provide.
var connectionString = new SqlConnectionStringBuilder
{
    DataSource = $"tcp:{server},1433",
    InitialCatalog = database,
    Authentication = SqlAuthenticationMethod.ActiveDirectoryDefault,
    Encrypt = SqlConnectionEncryptOption.Mandatory,
    ConnectTimeout = 60,
}.ConnectionString;

await using var connection = new SqlConnection(connectionString);
try
{
    await OpenWithRetryAsync(connection);
}
catch (SqlException problem)
{
    Console.Error.WriteLine($"Could not connect to {database} on {server}: {problem.Message.Split('\n')[0]}");
    Console.Error.WriteLine("Check that you are signed in (az login) as the SQL Entra admin, and that the server accepts your address (Azure services are allowed by default).");
    return 3;
}

if (await ScalarAsync(connection, "SELECT COUNT(*) FROM sys.database_principals WHERE name = @name AND type IN ('E', 'X')", principal) == 0)
{
    try
    {
        await ExecuteAsync(connection, $"CREATE USER {Quote(principal)} FROM EXTERNAL PROVIDER");
        Console.WriteLine($"Created database user {principal}.");
    }
    catch (SqlException problem)
    {
        Console.Error.WriteLine($"Could not create the database user {principal}: {problem.Message}");
        Console.Error.WriteLine("Run this script once as a person who is the SQL Entra admin (or in its admin group), see infra/grant-sql-access.cs.");
        return 2;
    }
}
else
{
    Console.WriteLine($"Database user {principal} already exists.");
}

foreach (var role in new[] { "db_datareader", "db_datawriter" })
{
    if (await ScalarAsync(connection, "SELECT ISNULL(IS_ROLEMEMBER(@role, @name), 0)", principal, role) == 1)
    {
        Console.WriteLine($"{principal} is already in {role}.");
    }
    else
    {
        await ExecuteAsync(connection, $"ALTER ROLE {Quote(role)} ADD MEMBER {Quote(principal)}");
        Console.WriteLine($"Added {principal} to {role}.");
    }
}

return 0;

static string Quote(string identifier) => "[" + identifier.Replace("]", "]]", StringComparison.Ordinal) + "]";

static async Task OpenWithRetryAsync(SqlConnection connection)
{
    // A new firewall rule or a just-created server can take a few minutes to start answering.
    for (var attempt = 1; ; attempt++)
    {
        try
        {
            await connection.OpenAsync();
            return;
        }
        catch (SqlException problem) when (attempt < 4)
        {
            Console.WriteLine($"Could not connect yet ({problem.Message.Split('\n')[0]}); retrying in 10 seconds.");
            await Task.Delay(TimeSpan.FromSeconds(10));
        }
    }
}

static async Task<int> ScalarAsync(SqlConnection connection, string sql, string name, string? role = null)
{
    await using var command = new SqlCommand(sql, connection);
    command.Parameters.AddWithValue("@name", name);
    if (role is not null)
    {
        command.Parameters.AddWithValue("@role", role);
    }

    return Convert.ToInt32(await command.ExecuteScalarAsync(), System.Globalization.CultureInfo.InvariantCulture);
}

static async Task ExecuteAsync(SqlConnection connection, string sql)
{
    await using var command = new SqlCommand(sql, connection);
    await command.ExecuteNonQueryAsync();
}
