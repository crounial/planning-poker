using PlanningPoker.Domain.Export;

namespace PlanningPoker.Domain.Tests;

public sealed class CsvTextTests
{
    [Theory]
    [InlineData("=1+1", "'=1+1")]
    [InlineData("+cmd", "'+cmd")]
    [InlineData("-2", "'-2")]
    [InlineData("@SUM(A1)", "'@SUM(A1)")]
    [InlineData("\t=cmd", "'\t=cmd")]
    [InlineData(" =1+1", "' =1+1")]
    [InlineData("|trap", "'|trap")]
    [InlineData("\r=cmd", "\"'\r=cmd\"")]
    [InlineData("\n=cmd", "\"'\n=cmd\"")]
    public void Formula_like_values_are_prefixed_with_a_quote(string raw, string escaped)
    {
        Assert.True(CsvText.NeedsFormulaGuard(raw));
        Assert.Equal(escaped, CsvText.Field(raw));
    }

    [Theory]
    [InlineData("5")]
    [InlineData("Login page")]
    [InlineData("Story 1")]
    [InlineData("")]
    [InlineData("Ada")]
    public void Ordinary_values_are_left_alone(string raw)
    {
        Assert.False(CsvText.NeedsFormulaGuard(raw));
        Assert.Equal(raw, CsvText.Field(raw));
    }

    [Fact]
    public void Null_is_an_empty_field()
    {
        Assert.False(CsvText.NeedsFormulaGuard(null));
        Assert.Equal(string.Empty, CsvText.Field(null));
    }

    [Fact]
    public void Quotes_commas_and_line_breaks_are_quoted_and_formulas_are_still_guarded()
    {
        Assert.Equal("\"Hello, world\"", CsvText.Field("Hello, world"));
        Assert.Equal("\"He said \"\"hi\"\"\"", CsvText.Field("He said \"hi\""));
        Assert.Equal("\"a\nb\"", CsvText.Field("a\nb"));
        Assert.Equal("\"'=1,2\"", CsvText.Field("=1,2"));
    }

    [Fact]
    public void Lines_join_fields_with_commas()
    {
        Assert.Equal("Story 1,5,'=1+1", CsvText.Line("Story 1", "5", "=1+1"));
    }
}
