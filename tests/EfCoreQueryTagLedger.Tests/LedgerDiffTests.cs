namespace EfCoreQueryTagLedger.Tests;

public sealed class LedgerDiffTests : IDisposable
{
    private readonly TestDb _db = new();

    public void Dispose() => _db.Dispose();

    private void Build141()
    {
        using var ctx = _db.Create("1.4.1");
        _ = ctx.Blogs.Where(b => b.Rating > 3).TagCallSite("Repo.cs", 10, "TopRated").ToList();
        _ = ctx.Blogs.OrderBy(b => b.Name).TagCallSite("Repo.cs", 20, "Sorted").ToList();
        _ = ctx.Blogs.TagCallSite("Legacy.cs", 5, "Old").Count();
    }

    private void Build142()
    {
        using var ctx = _db.Create("1.4.2");
        // Same shape, line shifted: must count as unchanged.
        _ = ctx.Blogs.Where(b => b.Rating > 3).TagCallSite("Repo.cs", 14, "TopRated").ToList();
        // LINQ refactor that changes SQL.
        _ = ctx.Blogs.OrderByDescending(b => b.Name).TagCallSite("Repo.cs", 24, "Sorted").ToList();
        _ = ctx.Blogs.Select(b => b.Name).TagCallSite("Names.cs", 3, "AllNames").ToList();
    }

    [Fact]
    public void Compare_ReportsAddedRemovedAndChanged()
    {
        Build141();
        Build142();
        var diff = LedgerDiff.Compare(_db.Ledger, "1.4.1", "1.4.2");

        Assert.Equal("Names.cs#AllNames", Assert.Single(diff.Added).SiteKey);
        Assert.Equal("Legacy.cs#Old", Assert.Single(diff.Removed).SiteKey);
        var changed = Assert.Single(diff.Changed);
        Assert.Equal("Repo.cs#Sorted", changed.SiteKey);
        Assert.Contains("DESC", changed.After[0].NormalizedSql, StringComparison.Ordinal);
        Assert.DoesNotContain("DESC", changed.Before[0].NormalizedSql, StringComparison.Ordinal);
        Assert.Equal(1, diff.Unchanged);
    }

    [Fact]
    public void OpenReadOnly_RecordThrows()
    {
        Build141();
        _db.Ledger.Flush();
        using var readOnly = QueryLedger.OpenReadOnly(_db.LedgerPath);
        Assert.Throws<InvalidOperationException>(() => readOnly.Record("1.4.3", null, "f", "SELECT 1"));
    }

    [Fact]
    public void Compare_SameBuild_HasNoChanges()
    {
        Build141();
        var diff = LedgerDiff.Compare(_db.Ledger, "1.4.1", "1.4.1");
        Assert.False(diff.HasChanges);
        Assert.Equal(3, diff.Unchanged);
    }

    [Fact]
    public void Compare_UnknownBuild_Throws()
    {
        Build141();
        Assert.Throws<ArgumentException>(() => LedgerDiff.Compare(_db.Ledger, "1.4.1", "9.9.9"));
    }

    [Fact]
    public void Compare_SiteWithExtraShape_IsChanged()
    {
        var before = new[] { Entry("a", "K", "f1") };
        var after = new[] { Entry("b", "K", "f1"), Entry("b", "K", "f2") };
        var diff = LedgerDiff.Compare("a", before, "b", after);
        var change = Assert.Single(diff.Changes);
        Assert.Equal(ShapeChangeKind.Changed, change.Kind);
        Assert.Equal(2, change.After.Count);
    }

    [Fact]
    public void Compare_OrderOfEntries_DoesNotMatter()
    {
        var before = new[] { Entry("a", "K", "f2"), Entry("a", "K", "f1") };
        var after = new[] { Entry("b", "K", "f1"), Entry("b", "K", "f2") };
        Assert.False(LedgerDiff.Compare("a", before, "b", after).HasChanges);
    }

    [Fact]
    public void ResetBuild_ClearsObservationsButKeepsFirstSeen()
    {
        Build141();
        _db.Ledger.ResetBuild("1.4.1");
        Assert.Empty(_db.Ledger.GetEntries("1.4.1"));
        Assert.DoesNotContain("1.4.1", _db.Ledger.GetBuilds());
        Build142();
        var topRated = _db.Ledger.GetEntries("1.4.2").Single(e => e.SiteKey == "Repo.cs#TopRated");
        Assert.Equal("1.4.1", topRated.FirstSeenBuild);
    }

    [Fact]
    public void Ledger_PersistsAcrossInstances()
    {
        Build141();
        var reopened = new QueryLedger(_db.LedgerPath);
        Assert.Equal(["1.4.1"], reopened.GetBuilds());
        Assert.Equal(3, reopened.GetEntries("1.4.1").Count);
    }

    [Fact]
    public void Markdown_ContainsSectionsAndSql()
    {
        Build141();
        Build142();
        var md = DiffFormatter.Format(LedgerDiff.Compare(_db.Ledger, "1.4.1", "1.4.2"), "markdown");
        Assert.Contains("## Query ledger: `1.4.1` -> `1.4.2`", md, StringComparison.Ordinal);
        Assert.Contains("| 1 | 1 | 1 | 1 |", md, StringComparison.Ordinal);
        Assert.Contains("### Added", md, StringComparison.Ordinal);
        Assert.Contains("### Removed", md, StringComparison.Ordinal);
        Assert.Contains("### Changed", md, StringComparison.Ordinal);
        Assert.Contains("```sql", md, StringComparison.Ordinal);
    }

    [Fact]
    public void Text_NoChanges_IsSingleSummaryLine()
    {
        var diff = LedgerDiff.Compare("a", [Entry("a", "K", "f")], "b", [Entry("b", "K", "f")]);
        Assert.Equal("Query ledger a -> b: 0 added, 0 removed, 0 changed, 1 unchanged\n", DiffFormatter.Format(diff, "text"));
    }

    [Fact]
    public void Format_Unknown_Throws()
    {
        var diff = LedgerDiff.Compare("a", [], "b", []);
        Assert.Throws<ArgumentException>(() => DiffFormatter.Format(diff, "xml"));
    }

    private static LedgerEntry Entry(string build, string key, string fp) =>
        new(build, key, key + ":1", fp, "SELECT " + fp, 1, build);
}
