using System.Buffers.Text;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using PlanningPoker.Api.Auth;
using PlanningPoker.Domain.Users;

namespace PlanningPoker.Api.Tests.Auth;

public sealed class MembershipPolicyTests
{
    private const string Org = "fake-org";

    private static GitHubResult<OrgMembership> Answer(string state, string role, string org = Org) =>
        new(GitHubOutcome.Ok, new OrgMembership(state, role, org));

    [Theory]
    [InlineData("active", "member", OrgRole.Member)]
    [InlineData("active", "admin", OrgRole.Admin)]
    [InlineData("ACTIVE", "Admin", OrgRole.Admin)]
    public void Active_members_and_admins_of_the_organization_are_allowed(string state, string role, OrgRole expected)
    {
        var decision = MembershipPolicy.Decide(Answer(state, role), Org);

        Assert.True(decision.Allowed);
        Assert.Equal(expected, decision.Role);
        Assert.Null(decision.Reason);
    }

    [Fact]
    public void The_organization_name_is_compared_without_regard_to_case()
    {
        Assert.True(MembershipPolicy.Decide(Answer("active", "member", "FAKE-Org"), Org).Allowed);
    }

    [Theory]
    [InlineData("pending", "member", "Pending")]
    [InlineData("pending", "admin", "Pending")]
    [InlineData("active", "billing_manager", "BillingManager")]
    [InlineData("active", "owner", "Unavailable")]
    [InlineData("suspended", "member", "Unavailable")]
    [InlineData("", "", "Unavailable")]
    public void Everything_else_that_GitHub_can_say_about_the_membership_is_refused(string state, string role, string reason)
    {
        var decision = MembershipPolicy.Decide(Answer(state, role), Org);

        Assert.False(decision.Allowed);
        Assert.Equal(Enum.Parse<DenialReason>(reason), decision.Reason);
    }

    [Fact]
    public void An_answer_about_a_different_organization_is_refused()
    {
        var decision = MembershipPolicy.Decide(Answer("active", "member", "some-other-org"), Org);

        Assert.False(decision.Allowed);
        Assert.Equal(DenialReason.Unavailable, decision.Reason);
    }

    [Theory]
    [InlineData("NotFound", "NotMember")]
    [InlineData("Forbidden", "Blocked")]
    [InlineData("Unauthorized", "Unavailable")]
    [InlineData("RateLimited", "Unavailable")]
    [InlineData("Unavailable", "Unavailable")]
    [InlineData("Redirected", "Unavailable")]
    [InlineData("Misconfigured", "Unavailable")]
    public void A_failed_lookup_never_allows_anyone(string outcome, string reason)
    {
        var decision = MembershipPolicy.Decide(new GitHubResult<OrgMembership>(Enum.Parse<GitHubOutcome>(outcome)), Org);

        Assert.False(decision.Allowed);
        Assert.Equal(Enum.Parse<DenialReason>(reason), decision.Reason);
    }

    [Fact]
    public void An_ok_answer_without_a_body_is_refused()
    {
        Assert.False(MembershipPolicy.Decide(new GitHubResult<OrgMembership>(GitHubOutcome.Ok), Org).Allowed);
    }
}

public sealed class ReturnUrlTests
{
    [Theory]
    [InlineData("/", "/")]
    [InlineData("/r/ABC123", "/r/ABC123")]
    [InlineData("/r/ABC123?x=1#top", "/r/ABC123?x=1#top")]
    public void A_path_on_this_site_is_kept(string candidate, string expected)
    {
        Assert.Equal(expected, ReturnUrl.Sanitize(candidate));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("https://evil.example/")]
    [InlineData("http://evil.example/r/ABC")]
    [InlineData("//evil.example/")]
    [InlineData("/\\evil.example")]
    [InlineData("\\\\evil.example")]
    [InlineData("/r/ok\\..\\evil")]
    [InlineData("javascript:alert(1)")]
    [InlineData("evil.example")]
    [InlineData("/r/a\r\nSet-Cookie: x=y")]
    [InlineData("/r/a\tb")]
    [InlineData("/api/auth/me")]
    [InlineData("/API/rooms")]
    [InlineData("/hubs/room")]
    public void Anything_that_could_leave_the_site_or_hit_the_API_becomes_the_home_page(string? candidate)
    {
        Assert.Equal("/", ReturnUrl.Sanitize(candidate));
    }

    [Fact]
    public void A_very_long_path_becomes_the_home_page()
    {
        Assert.Equal("/", ReturnUrl.Sanitize("/" + new string('a', 500)));
    }
}

public sealed class GitHubOptionsTests
{
    private static GitHubOptions Complete() => new()
    {
        Organization = "fake-org",
        ClientId = "fake-client-id",
        ClientSecret = "fake-client-secret",
        PrivateKey = "fake-key",
    };

    [Fact]
    public void There_is_no_default_organization()
    {
        var options = new GitHubOptions();

        Assert.Equal(string.Empty, options.Organization);
        Assert.False(options.IsConfigured);
        Assert.False(options.HasAppKey);
    }

    [Fact]
    public void A_complete_setup_has_no_problems_in_production()
    {
        Assert.Empty(Complete().Problems(production: true));
    }

    [Fact]
    public void An_unconfigured_setup_is_fine_outside_production_but_not_in_it()
    {
        var options = new GitHubOptions();

        Assert.Empty(options.Problems(production: false));
        var problems = options.Problems(production: true);
        Assert.Contains(problems, p => p.Contains("GitHub:Organization", StringComparison.Ordinal));
        Assert.Contains(problems, p => p.Contains("GitHub:ClientSecret", StringComparison.Ordinal));
        Assert.Contains(problems, p => p.Contains("GitHub:PrivateKey", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData("@Microsoft.KeyVault(SecretUri=https://vault.example/secrets/x)")]
    [InlineData("  @Microsoft.KeyVault(VaultName=v;SecretName=s)")]
    public void An_unresolved_key_vault_reference_is_a_problem_even_outside_production(string reference)
    {
        var options = Complete();
        options.ClientSecret = reference;
        options.PrivateKey = reference;

        var problems = options.Problems(production: false);

        Assert.Contains(problems, p => p.Contains("ClientSecret", StringComparison.Ordinal) && p.Contains("Key Vault", StringComparison.Ordinal));
        Assert.Contains(problems, p => p.Contains("PrivateKey", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData("-bad")]
    [InlineData("has space")]
    [InlineData("under_score")]
    [InlineData("a/b")]
    public void A_malformed_organization_is_a_problem(string organization)
    {
        var options = Complete();
        options.Organization = organization;

        Assert.NotEmpty(options.Problems(production: true));
    }

    [Fact]
    public void Custom_endpoints_are_refused_in_production_unless_explicitly_allowed()
    {
        var options = Complete();
        options.TokenEndpoint = new Uri("http://localhost:5090/login/oauth/access_token");

        Assert.Contains(options.Problems(production: true), p => p.Contains("TokenEndpoint", StringComparison.Ordinal));
        Assert.Empty(options.Problems(production: false));

        options.AllowCustomEndpoints = true;
        Assert.Empty(options.Problems(production: true));
    }
}

public sealed class GitHubAppJwtTests
{
    private static readonly DateTimeOffset _now = new(2026, 12, 4, 12, 0, 0, TimeSpan.Zero);

    [Fact]
    public void The_token_has_the_claims_and_signature_GitHub_requires()
    {
        using var key = RSA.Create(2048);

        var jwt = GitHubAppJwt.Create("fake-client-id", key, _now);

        var parts = jwt.Split('.');
        Assert.Equal(3, parts.Length);
        using var header = JsonDocument.Parse(Base64Url.DecodeFromChars(parts[0]));
        Assert.Equal("RS256", header.RootElement.GetProperty("alg").GetString());
        using var payload = JsonDocument.Parse(Base64Url.DecodeFromChars(parts[1]));
        var iat = payload.RootElement.GetProperty("iat").GetInt64();
        var exp = payload.RootElement.GetProperty("exp").GetInt64();
        Assert.Equal(_now.ToUnixTimeSeconds() - 60, iat);
        Assert.True(exp - _now.ToUnixTimeSeconds() <= 600, "exp must be at most 10 minutes ahead of now");
        Assert.True(exp > _now.ToUnixTimeSeconds());
        Assert.Equal("fake-client-id", payload.RootElement.GetProperty("iss").GetString());
        Assert.True(key.VerifyData(
            Encoding.ASCII.GetBytes(parts[0] + "." + parts[1]),
            Base64Url.DecodeFromChars(parts[2]),
            HashAlgorithmName.SHA256,
            RSASignaturePadding.Pkcs1));
    }

    [Fact]
    public void A_private_key_can_be_given_as_PEM_with_escaped_newlines_or_as_base64()
    {
        using var source = RSA.Create(2048);
        var pem = source.ExportPkcs8PrivateKeyPem();
        var oneLine = pem.Replace("\r\n", "\\n", StringComparison.Ordinal).Replace("\n", "\\n", StringComparison.Ordinal);
        var base64 = Convert.ToBase64String(Encoding.UTF8.GetBytes(pem));
        var rsaKeyPem = source.ExportRSAPrivateKeyPem();

        foreach (var form in new[] { pem, oneLine, base64, rsaKeyPem })
        {
            using var loaded = GitHubPrivateKey.Load(form);
            Assert.Equal(source.ExportRSAPublicKeyPem(), loaded.ExportRSAPublicKeyPem());
        }
    }

    [Theory]
    [InlineData("not a key")]
    [InlineData("-----BEGIN PRIVATE KEY-----\nAAAA\n-----END PRIVATE KEY-----")]
    public void An_unreadable_key_fails_without_echoing_what_was_given(string bad)
    {
        var exception = Assert.Throws<FormatException>(() => GitHubPrivateKey.Load(bad));

        Assert.DoesNotContain("AAAA", exception.Message, StringComparison.Ordinal);
        Assert.DoesNotContain("not a key", exception.Message, StringComparison.Ordinal);
    }
}
