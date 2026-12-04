using PlanningPoker.Domain.Rooms;

namespace PlanningPoker.Domain.Tests;

public sealed class PassphraseHasherTests
{
    // Few iterations keep unit tests fast; the format and verification logic are identical.
    private const int FastIterations = 1000;

    [Fact]
    public void Correct_passphrase_verifies_and_wrong_one_does_not()
    {
        var stored = PassphraseHasher.Hash("correct horse", FastIterations);

        Assert.True(PassphraseHasher.Verify("correct horse", stored));
        Assert.False(PassphraseHasher.Verify("Correct horse", stored));
        Assert.False(PassphraseHasher.Verify(string.Empty, stored));
    }

    [Fact]
    public void Stored_value_has_the_documented_format_and_does_not_contain_the_passphrase()
    {
        var stored = PassphraseHasher.Hash("correct horse", FastIterations);

        var parts = stored.Split('$');
        Assert.Equal(4, parts.Length);
        Assert.Equal("pbkdf2-sha256", parts[0]);
        Assert.Equal("1000", parts[1]);
        Assert.DoesNotContain("correct horse", stored, StringComparison.Ordinal);
    }

    [Fact]
    public void Same_passphrase_hashes_differently_each_time()
    {
        Assert.NotEqual(
            PassphraseHasher.Hash("same", FastIterations),
            PassphraseHasher.Hash("same", FastIterations));
    }

    [Fact]
    public void Default_iteration_count_follows_owasp_guidance()
    {
        Assert.Equal(600_000, PassphraseHasher.DefaultIterations);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("plain text")]
    [InlineData("pbkdf2-sha256$abc$AAAA$AAAA")]
    [InlineData("pbkdf2-sha256$0$AAAA$AAAA")]
    [InlineData("pbkdf2-sha256$1000$not base64!$AAAA")]
    [InlineData("other$1000$AAAA$AAAA")]
    public void Malformed_stored_values_never_verify(string? stored)
    {
        Assert.False(PassphraseHasher.Verify("anything", stored));
    }
}
