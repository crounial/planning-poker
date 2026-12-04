using PlanningPoker.Domain.Rooms;

namespace PlanningPoker.Domain.Tests;

public sealed class ParticipantTokenTests
{
    [Fact]
    public void Token_is_url_safe_and_hash_matches_it()
    {
        var (token, hash) = ParticipantToken.Create();

        Assert.Equal(43, token.Length); // 32 random bytes, base64url without padding
        Assert.Matches("^[A-Za-z0-9_-]+$", token);
        Assert.Equal(ParticipantToken.HashLength, hash.Length);
        Assert.Matches("^[0-9a-f]{64}$", hash);
        Assert.Equal(hash, ParticipantToken.Hash(token));
    }

    [Fact]
    public void Hash_does_not_contain_or_reveal_the_token()
    {
        var (token, hash) = ParticipantToken.Create();

        Assert.NotEqual(token, hash);
        Assert.DoesNotContain(token, hash, StringComparison.Ordinal);
    }

    [Fact]
    public void Tokens_are_unique()
    {
        var tokens = Enumerable.Range(0, 1000).Select(_ => ParticipantToken.Create().Token).ToHashSet();

        Assert.Equal(1000, tokens.Count);
    }

    [Fact]
    public void Hash_is_deterministic_and_known()
    {
        // SHA-256("abc"), lower-case hex.
        Assert.Equal(
            "ba7816bf8f01cfea414140de5dae2223b00361a396177a9cb410ff61f20015ad",
            ParticipantToken.Hash("abc"));
    }
}
