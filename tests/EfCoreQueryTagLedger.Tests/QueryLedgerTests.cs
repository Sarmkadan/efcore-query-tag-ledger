namespace EfCoreQueryTagLedger.Tests;

public sealed class QueryLedgerTests : IDisposable
{
    private readonly string _directory = Path.Combine(Path.GetTempPath(), "qledger-tests", Guid.NewGuid().ToString("N"));

    public QueryLedgerTests() => Directory.CreateDirectory(_directory);

    public void Dispose()
    {
        try
        {
            Directory.Delete(_directory, true);
        }
        catch (IOException)
        {
        }
    }

    private string LedgerPath => Path.Combine(_directory, "ledger.db");

    [Fact]
    public void Record_NullSite_IsKeyedByFingerprint()
    {
        using var ledger = new QueryLedger(LedgerPath);
        ledger.Record("1.0", null, "fp1", "SELECT 1");

        var entry = Assert.Single(ledger.GetEntries("1.0"));
        Assert.Equal("sql:fp1", entry.SiteKey);
        Assert.Equal(string.Empty, entry.Location);
        Assert.Equal("fp1", entry.Fingerprint);
        Assert.Equal(1, entry.HitCount);
    }

    [Fact]
    public void Record_SameSiteNewLine_UpdatesLocationKeepsKey()
    {
        using var ledger = new QueryLedger(LedgerPath);
        ledger.Record("1.0", new CallSite("R.cs", 10, "Get"), "fp1", "SELECT 1");
        ledger.Record("1.0", new CallSite("R.cs", 25, "Get"), "fp1", "SELECT 1");

        var entry = Assert.Single(ledger.GetEntries("1.0"));
        Assert.Equal("R.cs#Get", entry.SiteKey);
        Assert.Equal("R.cs:25", entry.Location);
        Assert.Equal(2, entry.HitCount);
    }

    [Fact]
    public void Record_SameFingerprintAtTwoSites_GivesTwoEntries()
    {
        using var ledger = new QueryLedger(LedgerPath);
        ledger.Record("1.0", new CallSite("A.cs", 1, "Load"), "fp1", "SELECT 1");
        ledger.Record("1.0", new CallSite("B.cs", 2, "Load"), "fp1", "SELECT 1");

        var entries = ledger.GetEntries("1.0");
        Assert.Equal(2, entries.Count);
        Assert.Equal(["A.cs#Load", "B.cs#Load"], entries.Select(e => e.SiteKey));
        Assert.All(entries, e => Assert.Equal("fp1", e.Fingerprint));
        Assert.All(entries, e => Assert.Equal("SELECT 1", e.NormalizedSql));
        Assert.All(entries, e => Assert.Equal("1.0", e.FirstSeenBuild));
    }

    [Fact]
    public void Record_SameFingerprintLaterBuild_KeepsFirstSqlAndFirstSeen()
    {
        using var ledger = new QueryLedger(LedgerPath);
        ledger.Record("1.0", new CallSite("A.cs", 1, "Load"), "fp1", "SELECT first");
        ledger.Record("2.0", new CallSite("A.cs", 1, "Load"), "fp1", "SELECT second");

        var early = Assert.Single(ledger.GetEntries("1.0"));
        var late = Assert.Single(ledger.GetEntries("2.0"));
        Assert.Equal("SELECT first", early.NormalizedSql);
        Assert.Equal("SELECT first", late.NormalizedSql);
        Assert.Equal("1.0", early.FirstSeenBuild);
        Assert.Equal("1.0", late.FirstSeenBuild);
    }

    [Fact]
    public void GetBuilds_ReturnsFirstRecordedOrder()
    {
        using var ledger = new QueryLedger(LedgerPath);
        ledger.Record("b", null, "fp1", "SELECT 1");
        ledger.Record("a", null, "fp1", "SELECT 1");
        ledger.Record("c", null, "fp1", "SELECT 1");

        Assert.Equal(["b", "a", "c"], ledger.GetBuilds());
    }

    [Fact]
    public void HasBuild_IsCaseSensitive()
    {
        using var ledger = new QueryLedger(LedgerPath);
        ledger.Record("Build-1", null, "fp1", "SELECT 1");

        Assert.True(ledger.HasBuild("Build-1"));
        Assert.False(ledger.HasBuild("build-1"));
        Assert.False(ledger.HasBuild("Build-1 "));
    }

    [Fact]
    public void GetEntries_OrderedBySiteThenFingerprint()
    {
        using var ledger = new QueryLedger(LedgerPath);
        ledger.Record("1.0", new CallSite("b.cs", 1, "X"), "a1", "SELECT 1");
        ledger.Record("1.0", new CallSite("a.cs", 1, "Y"), "z9", "SELECT 2");
        ledger.Record("1.0", new CallSite("a.cs", 1, "Y"), "a1", "SELECT 3");

        var keys = ledger.GetEntries("1.0").Select(e => (e.SiteKey, e.Fingerprint)).ToList();
        Assert.Equal([("a.cs#Y", "a1"), ("a.cs#Y", "z9"), ("b.cs#X", "a1")], keys);
    }

    [Fact]
    public void GetEntries_UnknownBuild_IsEmpty()
    {
        using var ledger = new QueryLedger(LedgerPath);
        ledger.Record("1.0", null, "fp1", "SELECT 1");

        Assert.Empty(ledger.GetEntries("2.0"));
    }

    [Fact]
    public void Constructor_CreatesMissingDirectories()
    {
        var parent = Path.Combine(_directory, "one", "two", "three");
        var path = Path.Combine(parent, "ledger.db");

        using var ledger = new QueryLedger(path);

        Assert.True(Directory.Exists(parent));
        Assert.True(File.Exists(path));
    }

    [Fact]
    public void Constructor_RelativePath_ExposesAbsoluteFilePath()
    {
        var relative = Path.GetRelativePath(Directory.GetCurrentDirectory(), LedgerPath);
        Assert.False(Path.IsPathRooted(relative));

        using var ledger = new QueryLedger(relative);

        Assert.True(Path.IsPathRooted(ledger.FilePath));
        Assert.Equal(Path.GetFullPath(LedgerPath), ledger.FilePath);
    }

    [Fact]
    public void Shared_SamePathDifferentSpelling_ReturnsSameInstance()
    {
        using var first = QueryLedger.Shared(LedgerPath);
        using var second = QueryLedger.Shared(Path.Combine(_directory, "sub", "..", "ledger.db"));

        Assert.Same(first, second);
    }

    [Fact]
    public void Shared_DifferentFiles_ReturnsDifferentInstances()
    {
        using var first = QueryLedger.Shared(LedgerPath);
        using var second = QueryLedger.Shared(Path.Combine(_directory, "other.db"));

        Assert.NotSame(first, second);
        Assert.NotEqual(first.FilePath, second.FilePath);
    }

    [Fact]
    public void Record_InvalidArguments_Throw()
    {
        using var ledger = new QueryLedger(LedgerPath);

        Assert.Throws<ArgumentException>(() => ledger.Record(" ", null, "fp1", "SELECT 1"));
        Assert.Throws<ArgumentException>(() => ledger.Record("1.0", null, "", "SELECT 1"));
        Assert.Throws<ArgumentNullException>(() => ledger.Record("1.0", null, "fp1", null!));
        Assert.Throws<ArgumentException>(() => ledger.GetEntries(" "));
        Assert.Throws<ArgumentException>(() => ledger.ResetBuild(" "));
        Assert.Throws<ArgumentException>(() => new QueryLedger("   "));
    }

    [Fact]
    public void ResetBuild_UnknownBuild_IsNoOp()
    {
        using var ledger = new QueryLedger(LedgerPath);
        ledger.Record("1.0", null, "fp1", "SELECT 1");

        ledger.ResetBuild("missing");

        Assert.Equal(["1.0"], ledger.GetBuilds());
        Assert.Single(ledger.GetEntries("1.0"));
    }

    [Fact]
    public void ResetBuild_ThenRecord_MovesBuildToEnd()
    {
        using var ledger = new QueryLedger(LedgerPath);
        ledger.Record("a", null, "fp1", "SELECT 1");
        ledger.Record("b", null, "fp1", "SELECT 1");

        ledger.ResetBuild("a");
        ledger.Record("a", null, "fp1", "SELECT 1");

        Assert.Equal(["b", "a"], ledger.GetBuilds());
    }

    [Fact]
    public void Record_LargeAndUnicodeValues_RoundTrip()
    {
        var sql = new string('x', 200_000);
        var site = new CallSite("Репо\\Класс.cs", 42, "Получить");
        using var ledger = new QueryLedger(LedgerPath);
        ledger.Record("сборка 1.0 beta", site, "фп-1", sql);

        var entry = Assert.Single(ledger.GetEntries("сборка 1.0 beta"));
        Assert.Equal("Репо\\Класс.cs#Получить", entry.SiteKey);
        Assert.Equal("Репо\\Класс.cs:42", entry.Location);
        Assert.Equal("фп-1", entry.Fingerprint);
        Assert.Equal(sql, entry.NormalizedSql);
        Assert.Equal("сборка 1.0 beta", entry.FirstSeenBuild);
    }
}
