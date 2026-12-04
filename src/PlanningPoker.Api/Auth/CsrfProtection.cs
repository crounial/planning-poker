using Microsoft.AspNetCore.Antiforgery;

namespace PlanningPoker.Api.Auth;

/// <summary>
/// Every state-changing API call is made with the session cookie, which browsers attach to requests started by other
/// sites too. So each POST, PUT, PATCH and DELETE under <c>/api</c> must carry the double-submit token: the
/// <c>XSRF-TOKEN</c> cookie (set by <c>GET /api/auth/me</c>) repeated in the <c>X-XSRF-TOKEN</c> header, which only
/// this site's own script can do. Angular's HTTP client does it by itself.
/// </summary>
internal static class CsrfProtection
{
    public static IApplicationBuilder UseCsrfProtection(this IApplicationBuilder app)
    {
        ArgumentNullException.ThrowIfNull(app);
        return app.Use(async (http, next) =>
        {
            if (IsUnsafeApiCall(http.Request))
            {
                var antiforgery = http.RequestServices.GetRequiredService<IAntiforgery>();
                try
                {
                    await antiforgery.ValidateRequestAsync(http);
                }
                catch (AntiforgeryValidationException)
                {
                    http.Response.Headers.CacheControl = "no-store";
                    await Results.Problem(
                        title: "Invalid or missing CSRF token",
                        detail: "Send the XSRF-TOKEN cookie's value in the X-XSRF-TOKEN header.",
                        statusCode: StatusCodes.Status400BadRequest).ExecuteAsync(http);
                    return;
                }
            }

            await next(http);
        });
    }

    private static bool IsUnsafeApiCall(HttpRequest request) =>
        request.Path.StartsWithSegments("/api")
        && !HttpMethods.IsGet(request.Method)
        && !HttpMethods.IsHead(request.Method)
        && !HttpMethods.IsOptions(request.Method)
        && !HttpMethods.IsTrace(request.Method);
}
