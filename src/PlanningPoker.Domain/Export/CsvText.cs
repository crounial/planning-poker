namespace PlanningPoker.Domain.Export;

/// <summary>
/// Builds CSV cells that are safe to open in a spreadsheet. Values that look like formulas are prefixed
/// with a single quote so Excel or Sheets will not execute them.
/// </summary>
public static class CsvText
{
    /// <summary>Characters that would start a formula (or a formula-like command) in Excel, Sheets, or LibreOffice.</summary>
    public static readonly char[] FormulaStarters = ['=', '+', '-', '@', '\t', '\r', '\n', '|'];

    /// <summary>True when a spreadsheet would treat this value as a formula, including after leading whitespace.</summary>
    public static bool NeedsFormulaGuard(string? value)
    {
        if (string.IsNullOrEmpty(value))
        {
            return false;
        }

        var text = value.AsSpan().TrimStart();
        return !text.IsEmpty && text[0] is '=' or '+' or '-' or '@' or '\t' or '\r' or '\n' or '|';
    }

    /// <summary>A single CSV field: formula-guarded when needed, then quoted if it contains a comma, quote, or line break.</summary>
    public static string Field(string? value)
    {
        var text = value ?? string.Empty;
        if (NeedsFormulaGuard(text))
        {
            text = "'" + text;
        }

        if (text.Contains('"') || text.Contains(',') || text.Contains('\r') || text.Contains('\n'))
        {
            return "\"" + text.Replace("\"", "\"\"", StringComparison.Ordinal) + "\"";
        }

        return text;
    }

    /// <summary>One CSV record with Windows (CRLF) line endings, without the trailing newline.</summary>
    public static string Line(params string?[] fields)
    {
        ArgumentNullException.ThrowIfNull(fields);
        return string.Join(',', fields.Select(Field));
    }
}
