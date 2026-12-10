namespace EfCoreQueryTagLedger;

/// <summary>
/// Optional normalization rules for <see cref="SqlNormalizer.Normalize(string, SqlNormalizerSettings)"/>.
/// The defaults reproduce the shapes that existing ledgers were recorded with.
/// </summary>
public sealed record SqlNormalizerSettings
{
    /// <summary>
    /// Gets a value indicating whether <c>column = ?</c> in a WHERE, AND, OR, ON, HAVING or WHEN predicate is
    /// folded to <c>column IN (?...)</c>. EF Core emits <c>=</c> for a one-element <c>Contains</c> and <c>IN</c> for
    /// longer lists, so enabling this gives both one fingerprint. Changing it alters the fingerprints of affected queries.
    /// </summary>
    public bool FoldSingleValueEquality { get; init; }
}
