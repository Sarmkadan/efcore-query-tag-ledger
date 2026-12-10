namespace EfCoreQueryTagLedger;

/// <summary>
/// One query shape observed at one call site in one build.
/// </summary>
/// <param name="Build">The build label.</param>
/// <param name="SiteKey">The stable call-site key (<c>file#member</c>), or <c>sql:&lt;fingerprint&gt;</c> for untagged queries.</param>
/// <param name="Location">The last seen <c>file:line</c>, or an empty string for untagged queries.</param>
/// <param name="Fingerprint">The fingerprint of the normalized SQL.</param>
/// <param name="NormalizedSql">The normalized SQL.</param>
/// <param name="HitCount">How many times the shape executed in this build.</param>
/// <param name="FirstSeenBuild">The first build in which this fingerprint was ever recorded.</param>
public sealed record LedgerEntry(
    string Build,
    string SiteKey,
    string Location,
    string Fingerprint,
    string NormalizedSql,
    long HitCount,
    string FirstSeenBuild);
