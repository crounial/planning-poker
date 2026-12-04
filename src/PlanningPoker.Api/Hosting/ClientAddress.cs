namespace PlanningPoker.Api.Hosting;

internal static class ClientAddress
{
    /// <summary>
    /// The caller's address as the app sees it: after the forwarded-headers middleware ran, the address of the
    /// original client, not of the proxy.
    /// </summary>
    public static string Of(HttpContext http)
    {
        ArgumentNullException.ThrowIfNull(http);
        return http.Connection.RemoteIpAddress?.ToString() ?? "unknown";
    }
}
