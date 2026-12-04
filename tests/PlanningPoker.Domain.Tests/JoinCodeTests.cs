using PlanningPoker.Domain.Rooms;

namespace PlanningPoker.Domain.Tests;

public sealed class JoinCodeTests
{
    [Fact]
    public void Generated_codes_are_well_formed_and_use_only_the_alphabet()
    {
        for (var i = 0; i < 500; i++)
        {
            var code = JoinCode.Generate();

            Assert.Equal(JoinCode.Length, code.Length);
            Assert.True(JoinCode.IsWellFormed(code), code);
        }
    }

    [Fact]
    public void Alphabet_leaves_out_look_alike_characters()
    {
        foreach (var c in "01OIL")
        {
            Assert.DoesNotContain(c, JoinCode.Alphabet);
        }
    }

    [Fact]
    public void Generated_codes_do_not_repeat_in_a_small_sample()
    {
        var codes = Enumerable.Range(0, 1000).Select(_ => JoinCode.Generate()).ToHashSet();

        Assert.Equal(1000, codes.Count);
    }

    [Theory]
    [InlineData("abc234", "ABC234")]
    [InlineData("  abc234 ", "ABC234")]
    [InlineData("ABC234", "ABC234")]
    [InlineData(null, "")]
    public void Normalize_trims_and_upper_cases(string? input, string expected)
    {
        Assert.Equal(expected, JoinCode.Normalize(input));
    }

    [Theory]
    [InlineData("")]
    [InlineData("ABC23")]
    [InlineData("ABC2345")]
    [InlineData("ABC10O")]
    [InlineData("abc234")]
    [InlineData("ABC 23")]
    public void Malformed_codes_are_rejected(string code)
    {
        Assert.False(JoinCode.IsWellFormed(code));
    }
}
