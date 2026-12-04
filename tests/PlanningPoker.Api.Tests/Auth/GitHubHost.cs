using System.Security.Cryptography;
using System.Text;
using Microsoft.Extensions.DependencyInjection;
using PlanningPoker.Api.Tests.Persistence;
using PlanningPoker.Api.Tests.Rooms;

namespace PlanningPoker.Api.Tests.Auth;

/// <summary>Fake GitHub settings. Production refuses to start without them, so tests that run in Production get these.</summary>
internal static class GitHubTestSettings
{
    private static readonly Lazy<string> _productionKey = new(() =>
    {
        using var rsa = RSA.Create(2048);
        return rsa.ExportPkcs8PrivateKeyPem();
    });

    public static Dictionary<string, string?> ForProduction() => new()
    {
        ["GitHub:Organization"] = FakeGitHub.Organization,
        ["GitHub:ClientId"] = FakeGitHub.ClientId,
        ["GitHub:ClientSecret"] = FakeGitHub.ClientSecret,
        ["GitHub:PrivateKey"] = _productionKey.Value,
    };
}

internal sealed record SignInAttempt(HttpClient Client, HttpResponseMessage Callback, Uri AuthorizeUrl, string Code, string State) : IDisposable
{
    public Uri? Location => Callback.Headers.Location;

    public IReadOnlyList<string> SetCookies =>
        Callback.Headers.TryGetValues("Set-Cookie", out var values) ? [.. values] : [];

    public void Dispose()
    {
        Callback.Dispose();
        Client.Dispose();
    }
}

/// <summary>The real API (real SQL Server) wired to a <see cref="FakeGitHub"/>: no request leaves the process.</summary>
internal sealed class GitHubHost : IAsyncDisposable
{
    private GitHubHost(ApiHarness api)
    {
        Api = api;
    }

    public ApiHarness Api { get; }

    public FakeGitHub GitHub => Api.GitHub!;

    public ManualTimeProvider? Clock => Api.Clock;

    public static async Task<GitHubHost> StartAsync(
        SqlServerFixture sql,
        IReadOnlyDictionary<string, string?>? settings = null,
        bool manualClock = false,
        bool withPrivateKey = true,
        Action<IServiceCollection>? services = null)
    {
        return new GitHubHost(await ApiHarness.StartAsync(
            sql,
            settings: settings,
            manualClock: manualClock,
            withPrivateKey: withPrivateKey,
            services: services));
    }

    /// <summary>Walks the browser flow without a browser: start, "approve on GitHub", callback. The client keeps its cookies.</summary>
    public Task<SignInAttempt> SignInAsync(
        string login,
        string returnUrl = "/",
        HttpClient? client = null,
        CancellationToken cancellationToken = default) =>
        Api.SignInAsync(login, returnUrl, client, cancellationToken);

    public static Dictionary<string, string> ParseQuery(Uri uri)
    {
        ArgumentNullException.ThrowIfNull(uri);
        return uri.Query.TrimStart('?')
            .Split('&', StringSplitOptions.RemoveEmptyEntries)
            .Select(pair => pair.Split('=', 2))
            .ToDictionary(
                pair => Uri.UnescapeDataString(pair[0]),
                pair => pair.Length > 1 ? Uri.UnescapeDataString(pair[1].Replace('+', ' ')) : string.Empty,
                StringComparer.Ordinal);
    }

    public async ValueTask DisposeAsync()
    {
        await Api.DisposeAsync();
    }

    public static string Encode(string value) => Convert.ToBase64String(Encoding.UTF8.GetBytes(value));
}
