namespace EfCoreQueryTagLedger;

/// <summary>Kind of change between two builds.</summary>
public enum ShapeChangeKind
{
    /// <summary>The call site or shape exists only in the newer build.</summary>
    Added,

    /// <summary>The call site or shape exists only in the older build.</summary>
    Removed,

    /// <summary>The call site exists in both builds but generates different SQL.</summary>
    Changed,
}

/// <summary>
/// One difference between two builds for a single call site.
/// </summary>
public sealed record ShapeChange(
    ShapeChangeKind Kind,
    string SiteKey,
    string Location,
    IReadOnlyList<LedgerEntry> Before,
    IReadOnlyList<LedgerEntry> After);

/// <summary>
/// The result of comparing two builds.
/// </summary>
public sealed record LedgerDiffResult(string From, string To, IReadOnlyList<ShapeChange> Changes, int Unchanged)
{
    /// <summary>Gets the added call sites.</summary>
    public IReadOnlyList<ShapeChange> Added => [.. Changes.Where(c => c.Kind == ShapeChangeKind.Added)];

    /// <summary>Gets the removed call sites.</summary>
    public IReadOnlyList<ShapeChange> Removed => [.. Changes.Where(c => c.Kind == ShapeChangeKind.Removed)];

    /// <summary>Gets the call sites whose SQL changed.</summary>
    public IReadOnlyList<ShapeChange> Changed => [.. Changes.Where(c => c.Kind == ShapeChangeKind.Changed)];

    /// <summary>Gets a value indicating whether any difference was found.</summary>
    public bool HasChanges => Changes.Count > 0;
}

/// <summary>
/// Compares the shapes recorded for two builds.
/// </summary>
public static class LedgerDiff
{
    /// <summary>
    /// Compares two builds stored in the ledger.
    /// </summary>
    public static LedgerDiffResult Compare(QueryLedger ledger, string from, string to)
    {
        ArgumentNullException.ThrowIfNull(ledger);
        foreach (var build in new[] { from, to })
        {
            if (!ledger.HasBuild(build))
            {
                throw new ArgumentException($"Build '{build}' has no recorded queries in {ledger.FilePath}.", nameof(ledger));
            }
        }

        return Compare(from, ledger.GetEntries(from), to, ledger.GetEntries(to));
    }

    /// <summary>
    /// Compares two sets of entries. Entries are grouped by call-site key; a site is changed when its set of
    /// fingerprints differs between the builds.
    /// </summary>
    public static LedgerDiffResult Compare(string from, IEnumerable<LedgerEntry> before, string to, IEnumerable<LedgerEntry> after)
    {
        ArgumentNullException.ThrowIfNull(before);
        ArgumentNullException.ThrowIfNull(after);
        var old = Group(before);
        var current = Group(after);
        var changes = new List<ShapeChange>();
        var unchanged = 0;

        foreach (var key in old.Keys.Union(current.Keys).Order(StringComparer.Ordinal))
        {
            var hasOld = old.TryGetValue(key, out var o);
            var hasNew = current.TryGetValue(key, out var n);
            if (hasOld && !hasNew)
            {
                changes.Add(new ShapeChange(ShapeChangeKind.Removed, key, o![0].Location, o, []));
            }
            else if (!hasOld && hasNew)
            {
                changes.Add(new ShapeChange(ShapeChangeKind.Added, key, n![0].Location, [], n));
            }
            else if (!o!.Select(e => e.Fingerprint).SequenceEqual(n!.Select(e => e.Fingerprint)))
            {
                changes.Add(new ShapeChange(ShapeChangeKind.Changed, key, n![0].Location, o!, n));
            }
            else
            {
                unchanged++;
            }
        }

        var ordered = changes.OrderBy(c => c.Kind).ThenBy(c => c.SiteKey, StringComparer.Ordinal).ToList();
        return new LedgerDiffResult(from, to, ordered, unchanged);
    }

    private static Dictionary<string, List<LedgerEntry>> Group(IEnumerable<LedgerEntry> entries) =>
        entries
            .GroupBy(e => e.SiteKey, StringComparer.Ordinal)
            .ToDictionary(
                g => g.Key,
                g => g.OrderBy(e => e.Fingerprint, StringComparer.Ordinal).ToList(),
                StringComparer.Ordinal);
}
