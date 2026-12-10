namespace EfCoreQueryTagLedger;

/// <summary>
/// A source location that issued a query.
/// </summary>
/// <param name="File">Source file path, already trimmed to the configured source root.</param>
/// <param name="Line">1-based line number.</param>
/// <param name="Member">Calling member name, used as the stable diff key together with the file.</param>
public sealed record CallSite(string File, int Line, string Member)
{
    /// <summary>
    /// Gets the key used to match the same call site across builds. Line numbers are excluded so that
    /// unrelated edits that shift code do not show up as changed queries.
    /// </summary>
    public string Key => $"{File}#{Member}";

    /// <summary>
    /// Gets the human-readable <c>file:line</c> location.
    /// </summary>
    public string Location => $"{File}:{Line}";
}
