using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;

namespace EfCoreQueryTagLedger.Tests;

public sealed class InterceptorTests : IDisposable
{
    private readonly TestDb _db = new();

    public void Dispose() => _db.Dispose();

    [Fact]
    public void TaggedQuery_IsRecordedWithCallSite()
    {
        using (var ctx = _db.Create("1.0.0"))
        {
            _ = ctx.Blogs.Where(b => b.Rating > 3).TagCallSite().ToList();
        }

        var entry = Assert.Single(_db.Ledger.GetEntries("1.0.0"));
        Assert.Equal("InterceptorTests.cs#TaggedQuery_IsRecordedWithCallSite", entry.SiteKey);
        Assert.StartsWith("InterceptorTests.cs:", entry.Location, StringComparison.Ordinal);
        Assert.Equal("1.0.0", entry.FirstSeenBuild);
        Assert.DoesNotContain("ledger-site", entry.NormalizedSql, StringComparison.Ordinal);
    }

    [Fact]
    public void ExecutedSql_ContainsFingerprintComment()
    {
        using (var ctx = _db.Create("1.0.0"))
        {
            _ = ctx.Blogs.TagCallSite().Count();
        }

        var entry = Assert.Single(_db.Ledger.GetEntries("1.0.0"));
        Assert.Contains(_db.ExecutedSql, s => s.Contains("-- query-ledger: fp=" + entry.Fingerprint, StringComparison.Ordinal));
    }

    [Fact]
    public void CommentDisabled_SqlIsUntouchedButStillRecorded()
    {
        using (var ctx = _db.Create("1.0.0", o => o.Comment(false)))
        {
            _ = ctx.Blogs.TagCallSite().ToList();
        }

        Assert.DoesNotContain(_db.ExecutedSql, s => s.Contains("query-ledger:", StringComparison.Ordinal));
        Assert.Single(_db.Ledger.GetEntries("1.0.0"));
    }

    [Fact]
    public void SameQueryDifferentParameters_SameFingerprint_HitCountIncrements()
    {
        using (var ctx = _db.Create("1.0.0"))
        {
            foreach (var min in new[] { 1, 3, 5 })
            {
                _ = ctx.Blogs.Where(b => b.Rating >= min).TagCallSite().ToList();
            }
        }

        var entry = Assert.Single(_db.Ledger.GetEntries("1.0.0"));
        Assert.Equal(3, entry.HitCount);
    }

    [Fact]
    public void Fingerprint_IsStableAcrossContextsAndBuilds()
    {
        string Run(string build)
        {
            using var ctx = _db.Create(build);
            _ = ctx.Blogs.Where(b => b.Name == "alpha").OrderBy(b => b.Id).TagCallSite("Fixed.cs", 10, "Load").ToList();
            return Assert.Single(_db.Ledger.GetEntries(build)).Fingerprint;
        }

        Assert.Equal(Run("a"), Run("b"));
        Assert.Equal("a", _db.Ledger.GetEntries("b")[0].FirstSeenBuild);
    }

    [Fact]
    public async Task AsyncQuery_IsRecorded()
    {
        await using (var ctx = _db.Create("1.0.0"))
        {
            _ = await ctx.Blogs.TagCallSite().FirstAsync(b => b.Name == "beta");
        }

        Assert.Single(_db.Ledger.GetEntries("1.0.0"));
    }

    [Fact]
    public void UntaggedQuery_WithStackWalk_ResolvesTestMethod()
    {
        using (var ctx = _db.Create("1.0.0"))
        {
            _ = ctx.Blogs.ToList();
        }

        var entry = Assert.Single(_db.Ledger.GetEntries("1.0.0"));
        Assert.Equal("InterceptorTests.cs#UntaggedQuery_WithStackWalk_ResolvesTestMethod", entry.SiteKey);
    }

    [Fact]
    public void UntaggedQuery_WithoutStackWalk_IsKeyedBySql()
    {
        using (var ctx = _db.Create("1.0.0", o => o.StackWalk(false)))
        {
            _ = ctx.Blogs.ToList();
        }

        var entry = Assert.Single(_db.Ledger.GetEntries("1.0.0"));
        Assert.Equal("sql:" + entry.Fingerprint, entry.SiteKey);
        Assert.Equal(string.Empty, entry.Location);
    }

    [Fact]
    public void SaveChanges_IsRecordedAsCommand()
    {
        using (var ctx = _db.Create("1.0.0", o => o.StackWalk(false)))
        {
            ctx.Blogs.Add(new Blog { Name = "delta", Rating = 1 });
            ctx.SaveChanges();
        }

        Assert.Contains(_db.Ledger.GetEntries("1.0.0"), e => e.NormalizedSql.StartsWith("INSERT INTO \"Blogs\"", StringComparison.Ordinal));
    }

    [Fact]
    public void ContainsQuery_ListsOfTwoAndThree_ShareFingerprint()
    {
        using (var ctx = _db.Create("1.0.0"))
        {
            int[] small = [1, 2];
            int[] large = [1, 2, 3];
            _ = ctx.Blogs.Where(b => small.Contains(b.Id)).TagCallSite("Ids.cs", 1, "ByIds").ToList();
            _ = ctx.Blogs.Where(b => large.Contains(b.Id)).TagCallSite("Ids.cs", 1, "ByIds").ToList();
        }

        var entry = Assert.Single(_db.Ledger.GetEntries("1.0.0"));
        Assert.EndsWith("IN (?...)", entry.NormalizedSql, StringComparison.Ordinal);
        Assert.Equal(2, entry.HitCount);
    }

    [Fact]
    public void ContainsQuery_DefaultOptions_SingleValueKeepsSeparateFingerprint()
    {
        using (var ctx = _db.Create("1.0.0"))
        {
            int[] one = [1];
            int[] two = [1, 2];
            _ = ctx.Blogs.Where(b => one.Contains(b.Id)).TagCallSite("Ids.cs", 1, "ByIds").ToList();
            _ = ctx.Blogs.Where(b => two.Contains(b.Id)).TagCallSite("Ids.cs", 1, "ByIds").ToList();
        }

        var entries = _db.Ledger.GetEntries("1.0.0");
        Assert.Equal(2, entries.Count);
        Assert.Contains(entries, e => e.NormalizedSql.EndsWith("\"b\".\"Id\" = ?", StringComparison.Ordinal));
        Assert.Contains(entries, e => e.NormalizedSql.EndsWith("\"b\".\"Id\" IN (?...)", StringComparison.Ordinal));
    }

    [Fact]
    public void ContainsQuery_FoldSingleValueEquality_ListSizes1_2And5_ShareFingerprint()
    {
        using (var ctx = _db.Create("1.0.0", o => o.FoldSingleValueEquality(true)))
        {
            int[] one = [1];
            int[] two = [1, 2];
            int[] five = [1, 2, 3, 4, 5];
            _ = ctx.Blogs.Where(b => one.Contains(b.Id)).TagCallSite("Ids.cs", 1, "ByIds").ToList();
            _ = ctx.Blogs.Where(b => two.Contains(b.Id)).TagCallSite("Ids.cs", 1, "ByIds").ToList();
            _ = ctx.Blogs.Where(b => five.Contains(b.Id)).TagCallSite("Ids.cs", 1, "ByIds").ToList();
        }

        var entry = Assert.Single(_db.Ledger.GetEntries("1.0.0"));
        Assert.EndsWith("IN (?...)", entry.NormalizedSql, StringComparison.Ordinal);
        Assert.Equal(3, entry.HitCount);
    }

    [Fact]
    public void UseQueryLedger_WithStorePath_SharesLedgerInstance()
    {
        var path = Path.Combine(_db.Directory2, "shared.db");
        var builder = new DbContextOptionsBuilder<BlogContext>().UseQueryLedger(o => o.Store(path).Build("1.4.2"));
        Assert.Contains(builder.Options.Extensions, e => e.GetType().Name.Contains("CoreOptionsExtension", StringComparison.Ordinal));
        Assert.Same(QueryLedger.Shared(path), QueryLedger.Shared(path));
        Assert.True(File.Exists(path));
    }

    [Fact]
    public void Process_CalledTwiceOnSameCommand_CountsOnceAndTagsOnce()
    {
        var interceptor = CreateInterceptor("1.0.0");
        using var command = new SqliteCommand("SELECT \"Id\" FROM \"Blogs\"");

        interceptor.Process(command);
        interceptor.Process(command);

        Assert.Equal(1, CountLedgerLines(command.CommandText));
        Assert.Equal(1, Assert.Single(_db.Ledger.GetEntries("1.0.0")).HitCount);
    }

    [Fact]
    public void Process_CalledTwiceOnSameCommand_CommentDisabled_CountsOnce()
    {
        var interceptor = CreateInterceptor("1.0.0", o => o.Comment(false));
        using var command = new SqliteCommand("SELECT \"Id\" FROM \"Blogs\"");

        interceptor.Process(command);
        interceptor.Process(command);

        Assert.Equal("SELECT \"Id\" FROM \"Blogs\"", command.CommandText);
        Assert.Equal(1, Assert.Single(_db.Ledger.GetEntries("1.0.0")).HitCount);
    }

    [Fact]
    public void Process_ForeignInterceptorPrependsComment_OneLedgerLineAndOneHit()
    {
        var interceptor = CreateInterceptor("1.0.0");
        using var command = new SqliteCommand("SELECT \"Id\" FROM \"Blogs\"");

        // A foreign interceptor ahead of ours prepends its own comment, then ours runs.
        command.CommandText = "-- foreign: traced\n" + command.CommandText;
        interceptor.Process(command);

        // Its retry prepends another comment on top of the one we already wrote.
        command.CommandText = "-- foreign: traced\n" + command.CommandText;
        interceptor.Process(command);

        Assert.Equal(1, CountLedgerLines(command.CommandText));
        Assert.Contains("-- foreign: traced\n", command.CommandText, StringComparison.Ordinal);
        Assert.Equal(1, Assert.Single(_db.Ledger.GetEntries("1.0.0")).HitCount);
    }

    [Fact]
    public void Process_ForeignInterceptorPrependsComment_NewCommandIsCountedAgain()
    {
        var interceptor = CreateInterceptor("1.0.0");

        using (var first = new SqliteCommand("SELECT \"Id\" FROM \"Blogs\""))
        {
            first.CommandText = "-- foreign: traced\n" + first.CommandText;
            interceptor.Process(first);
        }

        using (var second = new SqliteCommand("SELECT \"Id\" FROM \"Blogs\""))
        {
            second.CommandText = "-- foreign: traced\n" + second.CommandText;
            interceptor.Process(second);
        }

        Assert.Equal(2, Assert.Single(_db.Ledger.GetEntries("1.0.0")).HitCount);
    }

    private CallSiteTagInterceptor CreateInterceptor(string build, Action<QueryLedgerOptions>? configure = null)
    {
        var options = new QueryLedgerOptions().Store(_db.LedgerPath).Build(build).StackWalk(false);
        configure?.Invoke(options);
        return new CallSiteTagInterceptor(options, _db.Ledger);
    }

    private static int CountLedgerLines(string text) =>
        text.Split('\n').Count(line => line.StartsWith(CallSiteTagInterceptor.CommentPrefix, StringComparison.Ordinal));
}
