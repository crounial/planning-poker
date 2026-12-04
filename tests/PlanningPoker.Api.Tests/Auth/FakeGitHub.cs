using System.Buffers.Text;
using System.Collections.Concurrent;
using System.Globalization;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace PlanningPoker.Api.Tests.Auth;

/// <summary>What <c>GET /user/memberships/orgs/{org}</c> answers for a fake account.</summary>
internal enum FakeMembership
{
    Member,
    Admin,
    Pending,
    BillingManager,
    NotAffiliated,
    Blocked,
    ServerError,
    RateLimited,
    WrongOrganization,
}

/// <summary>What <c>GET /orgs/{org}/members/{login}</c> answers (the installation token's periodic re-check).</summary>
internal enum FakeOrgCheck
{
    Member,
    NotMember,
    Redirect,
    Forbidden,
    ServerError,
    RateLimited,
}

internal sealed class FakeUser(long id, string login, string? name = null)
{
    public long Id { get; } = id;

    public string Login { get; } = login;

    public string? Name { get; set; } = name;

    public FakeMembership Membership { get; set; } = FakeMembership.Member;

    public FakeOrgCheck OrgCheck { get; set; } = FakeOrgCheck.Member;
}

internal sealed record FakeRequest(string Method, string Path, string? Authorization, string Body);

/// <summary>
/// An in-memory stand-in for github.com (OAuth endpoints and the REST calls the app makes). It never touches the
/// network: it is plugged in as the primary HTTP handler. The RSA key pair is generated per instance, and every
/// secret here is an obviously fake value. It verifies what the real service would: the client secret, PKCE, the
/// JWT's signature and claims, and installation token expiry.
/// </summary>
internal sealed partial class FakeGitHub : HttpMessageHandler, IDisposable
{
    public const string Organization = "fake-org";
    public const string ClientId = "fake-client-id";
    public const string ClientSecret = "fake-client-secret";
    public const long InstallationId = 4242;

    public static readonly Uri Origin = new("http://fake-github.test/");

    private readonly TimeProvider _clock;
    private readonly ConcurrentDictionary<string, FakeUser> _users = new(StringComparer.OrdinalIgnoreCase);
    private readonly ConcurrentDictionary<string, (FakeUser User, string Challenge)> _codes = new();
    private readonly ConcurrentDictionary<string, FakeUser> _userTokens = new();
    private readonly ConcurrentDictionary<string, DateTimeOffset> _installationTokens = new();
    private readonly ConcurrentQueue<FakeRequest> _requests = new();
    private int _counter;

    public FakeGitHub(TimeProvider? clock = null)
    {
        _clock = clock ?? TimeProvider.System;
        AppKey = RSA.Create(2048);
        Add(new FakeUser(1001, "ada", "Ada Lovelace"));
        Add(new FakeUser(1002, "grace", "Grace Hopper"));
        Add(new FakeUser(1003, "linus"));
    }

    public RSA AppKey { get; }

    /// <summary>The private key as PEM, for <c>GitHub:PrivateKey</c>. Generated for this instance only.</summary>
    public string PrivateKeyPem => AppKey.ExportPkcs8PrivateKeyPem();

    /// <summary>The login the installation belongs to (a test can make it differ from the configured organization).</summary>
    public string InstallationAccount { get; set; } = Organization;

    public bool InstallationMissing { get; set; }

    public TimeSpan InstallationTokenLifetime { get; set; } = TimeSpan.FromHours(1);

    /// <summary>Makes the token endpoint fail, as if GitHub were down.</summary>
    public bool TokenEndpointDown { get; set; }

    public IReadOnlyCollection<FakeRequest> Requests => [.. _requests];

    public int InstallationTokensCreated => _counter;

    private readonly ConcurrentQueue<IReadOnlyDictionary<string, string>> _jwtClaims = new();

    public IReadOnlyCollection<IReadOnlyDictionary<string, string>> JwtClaimsSeen => [.. _jwtClaims];

    public ConcurrentBag<string> RevokedTokens { get; } = [];

    public ConcurrentBag<string> AllUserTokensEverIssued { get; } = [];

    /// <summary>Makes every installation token issued so far expire now (GitHub invalidated them early).</summary>
    public void ExpireInstallationTokens()
    {
        foreach (var token in _installationTokens.Keys)
        {
            _installationTokens[token] = DateTimeOffset.MinValue;
        }
    }

    /// <summary>Delay applied to installation token creation, so concurrency tests can overlap callers.</summary>
    public TimeSpan TokenCreationDelay { get; set; }

    public FakeUser this[string login] => _users[login];

    /// <summary>The account with this login, created when new, with the profile name set (null for none).</summary>
    public FakeUser EnsureUser(string login, string? name)
    {
        var user = _users.GetOrAdd(login, l => new FakeUser(StableId(l), l, name));
        user.Name = name;
        return user;
    }

    /// <summary>
    /// The same login always has the same GitHub id, on every fake and every restart, so a second host over the same
    /// database sees the same person (ids handed out in order would give them to different people).
    /// </summary>
    private static long StableId(string login)
    {
        var hash = 17L;
        foreach (var c in login.ToLowerInvariant())
        {
            hash = ((hash * 31) + c) % 900_000_000L;
        }

        return 100_000_000L + hash;
    }

    public FakeUser Add(FakeUser user)
    {
        _users[user.Login] = user;
        return user;
    }

    /// <summary>What the browser would get after the person approved the app on GitHub: a one-time code.</summary>
    public string IssueCode(string login, string codeChallenge)
    {
        var code = "fake-code-" + Guid.NewGuid().ToString("N");
        _codes[code] = (_users[login], codeChallenge);
        return code;
    }

    public void RemoveFromOrganization(string login)
    {
        var user = _users[login];
        user.Membership = FakeMembership.NotAffiliated;
        user.OrgCheck = FakeOrgCheck.NotMember;
    }

    /// <summary>A handler that forwards to this fake without taking ownership of it (HttpClient factories dispose handlers).</summary>
    public HttpMessageHandler AsHandler() => new Forwarder(this);

    public new void Dispose()
    {
        AppKey.Dispose();
        base.Dispose();
    }

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);

        var body = request.Content is null ? string.Empty : await request.Content.ReadAsStringAsync(cancellationToken);
        var path = request.RequestUri!.AbsolutePath;
        _requests.Enqueue(new FakeRequest(request.Method.Method, path, request.Headers.Authorization?.ToString(), body));

        var segments = path.Trim('/').Split('/');
        var method = request.Method.Method;
        var bearer = request.Headers.Authorization is { Scheme: "Bearer" } auth ? auth.Parameter : null;

        if (method == "POST" && path == "/login/oauth/access_token")
        {
            return TokenExchange(body);
        }

        if (method == "GET" && path == "/user")
        {
            return bearer is not null && _userTokens.TryGetValue(bearer, out var me) ? Json(UserJson(me)) : Status(401);
        }

        if (method == "GET" && segments is ["user", "memberships", "orgs", var org])
        {
            return bearer is not null && _userTokens.TryGetValue(bearer, out var member)
                ? Membership(member, org)
                : Status(401);
        }

        if (method == "DELETE" && segments is ["applications", _, "token"])
        {
            return RevokeToken(request, body);
        }

        if (method == "GET" && segments is ["orgs", var installedOrg, "installation"])
        {
            return OrgInstallation(bearer, installedOrg);
        }

        if (method == "POST" && segments is ["app", "installations", var id, "access_tokens"])
        {
            return await CreateInstallationTokenAsync(bearer, id, cancellationToken);
        }

        if (method == "GET" && segments is ["repos", var issueOwner, var issueRepo, "issues", var issueNumber])
        {
            return IssueResponse(request, bearer, issueOwner, issueRepo, issueNumber);
        }

        if (method == "GET" && segments is ["orgs", var memberOrg, "members", var login])
        {
            return OrgMember(bearer, memberOrg, login);
        }

        return Status(404);
    }

    private HttpResponseMessage TokenExchange(string body)
    {
        if (TokenEndpointDown)
        {
            return Status(503);
        }

        var form = ParseForm(body);
        if (form.GetValueOrDefault("client_id") != ClientId || form.GetValueOrDefault("client_secret") != ClientSecret)
        {
            return Json(new { error = "incorrect_client_credentials" });
        }

        if (!_codes.TryRemove(form.GetValueOrDefault("code") ?? string.Empty, out var issued))
        {
            return Json(new { error = "bad_verification_code" });
        }

        // PKCE: the verifier must hash to the challenge sent when the sign-in started.
        var verifier = form.GetValueOrDefault("code_verifier") ?? string.Empty;
        var expected = Base64Url.EncodeToString(SHA256.HashData(Encoding.ASCII.GetBytes(verifier)));
        if (verifier.Length == 0 || expected != issued.Challenge)
        {
            return Json(new { error = "bad_verification_code", error_description = "PKCE verification failed." });
        }

        var token = "ghu_fake" + Guid.NewGuid().ToString("N");
        _userTokens[token] = issued.User;
        AllUserTokensEverIssued.Add(token);
        return Json(new { access_token = token, token_type = "bearer", scope = string.Empty });
    }

    private static HttpResponseMessage Membership(FakeUser user, string org)
    {
        switch (user.Membership)
        {
            case FakeMembership.NotAffiliated:
                return Status(404);
            case FakeMembership.Blocked:
                return Status(403);
            case FakeMembership.ServerError:
                return Status(500);
            case FakeMembership.RateLimited:
                return Status(403, ("x-ratelimit-remaining", "0"));
        }

        var state = user.Membership == FakeMembership.Pending ? "pending" : "active";
        var role = user.Membership switch
        {
            FakeMembership.Admin => "admin",
            FakeMembership.BillingManager => "billing_manager",
            _ => "member",
        };
        var orgLogin = user.Membership == FakeMembership.WrongOrganization ? "some-other-org" : org;
        return Json(new
        {
            url = $"http://fake-github.test/orgs/{org}/memberships/{user.Login}",
            state,
            role,
            organization = new { login = orgLogin, id = 77 },
            user = UserJson(user),
        });
    }

    private HttpResponseMessage RevokeToken(HttpRequestMessage request, string body)
    {
        var expected = Convert.ToBase64String(Encoding.UTF8.GetBytes($"{ClientId}:{ClientSecret}"));
        if (request.Headers.Authorization is not { Scheme: "Basic" } basic || basic.Parameter != expected)
        {
            return Status(401);
        }

        using var json = JsonDocument.Parse(body);
        var token = json.RootElement.GetProperty("access_token").GetString()!;
        _userTokens.TryRemove(token, out _);
        RevokedTokens.Add(token);
        return Status(204);
    }

    private HttpResponseMessage OrgInstallation(string? jwt, string org)
    {
        if (!VerifyJwt(jwt))
        {
            return Status(401);
        }

        if (InstallationMissing)
        {
            return Status(404);
        }

        return Json(new
        {
            id = InstallationId,
            account = new { login = InstallationAccount, id = 77 },
            repository_selection = "selected",
        });
    }

    private async Task<HttpResponseMessage> CreateInstallationTokenAsync(string? jwt, string id, CancellationToken cancellationToken)
    {
        if (!VerifyJwt(jwt))
        {
            return Status(401);
        }

        if (id != InstallationId.ToString(CultureInfo.InvariantCulture))
        {
            return Status(404);
        }

        if (TokenCreationDelay > TimeSpan.Zero)
        {
            await Task.Delay(TokenCreationDelay, cancellationToken);
        }

        var count = Interlocked.Increment(ref _counter);
        var token = $"ghs_fake{count}_" + Guid.NewGuid().ToString("N");
        var expires = _clock.GetUtcNow() + InstallationTokenLifetime;
        _installationTokens[token] = expires;
        return Json(new { token, expires_at = expires.ToString("yyyy-MM-ddTHH:mm:ssZ", CultureInfo.InvariantCulture) }, HttpStatusCode.Created);
    }

    private HttpResponseMessage OrgMember(string? bearer, string org, string login)
    {
        if (bearer is null || !_installationTokens.TryGetValue(bearer, out var expires) || expires <= _clock.GetUtcNow())
        {
            return Status(401);
        }

        if (!_users.TryGetValue(login, out var user) || !string.Equals(org, Organization, StringComparison.OrdinalIgnoreCase))
        {
            return Status(404);
        }

        return user.OrgCheck switch
        {
            FakeOrgCheck.Member => Status(204),
            FakeOrgCheck.NotMember => Status(404),
            FakeOrgCheck.Redirect => Status(302),
            FakeOrgCheck.Forbidden => Status(403),
            FakeOrgCheck.ServerError => Status(500),
            _ => Status(403, ("x-ratelimit-remaining", "0")),
        };
    }

    /// <summary>Checks an app JWT the way GitHub does: RS256 signature, <c>iss</c>, <c>iat</c> not in the future, <c>exp</c> within 10 minutes.</summary>
    private bool VerifyJwt(string? jwt)
    {
        var parts = jwt?.Split('.');
        if (parts is not { Length: 3 })
        {
            return false;
        }

        using var header = JsonDocument.Parse(Base64Url.DecodeFromChars(parts[0]));
        if (header.RootElement.GetProperty("alg").GetString() != "RS256")
        {
            return false;
        }

        var signed = Encoding.ASCII.GetBytes(parts[0] + "." + parts[1]);
        if (!AppKey.VerifyData(signed, Base64Url.DecodeFromChars(parts[2]), HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1))
        {
            return false;
        }

        using var payload = JsonDocument.Parse(Base64Url.DecodeFromChars(parts[1]));
        var root = payload.RootElement;
        var iat = root.GetProperty("iat").GetInt64();
        var exp = root.GetProperty("exp").GetInt64();
        var iss = root.GetProperty("iss").GetString();
        var now = _clock.GetUtcNow().ToUnixTimeSeconds();
        _jwtClaims.Enqueue(new Dictionary<string, string>
        {
            ["iat"] = iat.ToString(CultureInfo.InvariantCulture),
            ["exp"] = exp.ToString(CultureInfo.InvariantCulture),
            ["iss"] = iss ?? string.Empty,
            ["now"] = now.ToString(CultureInfo.InvariantCulture),
        });
        return iss == ClientId && iat <= now && exp > now && exp - now <= 600;
    }

    private static object UserJson(FakeUser user) => new
    {
        id = user.Id,
        login = user.Login,
        name = user.Name,
        avatar_url = $"https://avatars.githubusercontent.com/u/{user.Id}?v=4",
    };

    private static Dictionary<string, string> ParseForm(string body) =>
        body.Split('&', StringSplitOptions.RemoveEmptyEntries)
            .Select(pair => pair.Split('=', 2))
            .ToDictionary(
                pair => Uri.UnescapeDataString(pair[0]),
                pair => pair.Length > 1 ? Uri.UnescapeDataString(pair[1].Replace('+', ' ')) : string.Empty,
                StringComparer.Ordinal);

    private static HttpResponseMessage Json(object value, HttpStatusCode status = HttpStatusCode.OK) =>
        new(status) { Content = new StringContent(JsonSerializer.Serialize(value), Encoding.UTF8, "application/json") };

    private static HttpResponseMessage Status(int status, params (string Name, string Value)[] headers)
    {
        var response = new HttpResponseMessage((HttpStatusCode)status);
        foreach (var (name, value) in headers)
        {
            response.Headers.TryAddWithoutValidation(name, value);
        }

        return response;
    }

    private sealed class Forwarder(FakeGitHub target) : HttpMessageHandler
    {
        private readonly HttpMessageInvoker _invoker = new(target, disposeHandler: false);

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            _invoker.SendAsync(request, cancellationToken);
    }
}
