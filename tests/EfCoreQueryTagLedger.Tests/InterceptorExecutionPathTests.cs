using Microsoft.EntityFrameworkCore;

namespace EfCoreQueryTagLedger.Tests;

public sealed class InterceptorExecutionPathTests : IDisposable
{
    private readonly TestDb _db = new();

    public void Dispose() => _db.Dispose();

    [Fact]
    public async Task CountAsync_ScalarAsync_IsRecordedAndCommented()
    {
        await using (var ctx = _db.Create("1.0.0"))
        {
            _ = await ctx.Blogs.TagCallSite().CountAsync();
        }

        var entry = Assert.Single(_db.Ledger.GetEntries("1.0.0"));
        Assert.Equal("InterceptorExecutionPathTests.cs#CountAsync_ScalarAsync_IsRecordedAndCommented", entry.SiteKey);
        Assert.Contains(_db.ExecutedSql, s => s.Contains("-- query-ledger: fp=" + entry.Fingerprint, StringComparison.Ordinal));
    }

    [Fact]
    public async Task AnyAsync_IsRecorded()
    {
        await using (var ctx = _db.Create("1.0.0"))
        {
            _ = await ctx.Blogs.Where(b => b.Rating > 4).TagCallSite().AnyAsync();
        }

        var entry = Assert.Single(_db.Ledger.GetEntries("1.0.0"));
        Assert.Equal("InterceptorExecutionPathTests.cs#AnyAsync_IsRecorded", entry.SiteKey);
        Assert.Single(_db.ExecutedSql);
    }

    [Fact]
    public async Task ExecuteUpdateAsync_IsRecordedWithCallSite()
    {
        await using (var ctx = _db.Create("1.0.0"))
        {
            _ = await ctx.Blogs.Where(b => b.Rating < 4).TagCallSite().ExecuteUpdateAsync(s => s.SetProperty(b => b.Rating, 4));
        }

        var entry = Assert.Single(_db.Ledger.GetEntries("1.0.0"));
        Assert.Equal("InterceptorExecutionPathTests.cs#ExecuteUpdateAsync_IsRecordedWithCallSite", entry.SiteKey);
        Assert.StartsWith("UPDATE \"Blogs\"", entry.NormalizedSql, StringComparison.Ordinal);
        Assert.Contains(_db.ExecutedSql, s => s.Contains("-- query-ledger: fp=" + entry.Fingerprint, StringComparison.Ordinal));
    }

    [Fact]
    public void ExecuteDelete_Sync_IsRecorded()
    {
        using (var ctx = _db.Create("1.0.0"))
        {
            _ = ctx.Blogs.Where(b => b.Rating < 4).TagCallSite().ExecuteDelete();
        }

        var entry = Assert.Single(_db.Ledger.GetEntries("1.0.0"));
        Assert.Equal("InterceptorExecutionPathTests.cs#ExecuteDelete_Sync_IsRecorded", entry.SiteKey);
        Assert.StartsWith("DELETE FROM \"Blogs\"", entry.NormalizedSql, StringComparison.Ordinal);
    }

    [Fact]
    public async Task SaveChangesAsync_InsertIsRecorded()
    {
        await using (var ctx = _db.Create("1.0.0", o => o.StackWalk(false)))
        {
            ctx.Blogs.Add(new Blog { Name = "delta", Rating = 1 });
            await ctx.SaveChangesAsync();
        }

        var entry = Assert.Single(_db.Ledger.GetEntries("1.0.0"));
        Assert.StartsWith("INSERT INTO \"Blogs\"", entry.NormalizedSql, StringComparison.Ordinal);
        Assert.Contains(_db.ExecutedSql, s => s.Contains("-- query-ledger: fp=" + entry.Fingerprint, StringComparison.Ordinal));
    }

    [Fact]
    public void FromSqlRaw_WithTag_ResolvesTag()
    {
        using (var ctx = _db.Create("1.0.0"))
        {
            _ = ctx.Blogs.FromSqlRaw("SELECT * FROM Blogs WHERE Rating > {0}", 3).TagCallSite().ToList();
        }

        var entry = Assert.Single(_db.Ledger.GetEntries("1.0.0"));
        Assert.Equal("InterceptorExecutionPathTests.cs#FromSqlRaw_WithTag_ResolvesTag", entry.SiteKey);
        Assert.Contains("RATING > ?", entry.NormalizedSql, StringComparison.Ordinal);
        Assert.DoesNotContain('3', entry.NormalizedSql);
    }

    [Fact]
    public void EachCommandRecordedExactlyOnce()
    {
        using (var ctx = _db.Create("1.0.0", o => o.StackWalk(false)))
        {
            ctx.Blogs.Add(new Blog { Name = "delta", Rating = 1 });
            ctx.Blogs.Add(new Blog { Name = "epsilon", Rating = 2 });
            ctx.SaveChanges();
        }

        Assert.NotEmpty(_db.ExecutedSql);
        var total = _db.Ledger.GetEntries("1.0.0").Sum(e => e.HitCount);
        Assert.Equal(_db.ExecutedSql.Count, total);
        Assert.All(_db.ExecutedSql, s => Assert.Equal(1, CountLedgerLines(s)));
    }

    [Fact]
    public async Task ExecutedSql_FirstLineIsFingerprintComment_ForEveryPath()
    {
        await using (var ctx = _db.Create("1.0.0", o => o.StackWalk(false)))
        {
            _ = ctx.Blogs.TagCallSite().ToList();
            _ = await ctx.Blogs.TagCallSite().CountAsync();
            _ = await ctx.Blogs.TagCallSite().AnyAsync();
            _ = ctx.Blogs.FromSqlRaw("SELECT * FROM Blogs WHERE Rating > {0}", 3).TagCallSite().ToList();
            _ = await ctx.Blogs.TagCallSite().ExecuteUpdateAsync(s => s.SetProperty(b => b.Rating, 4));
            ctx.Blogs.Add(new Blog { Name = "delta", Rating = 1 });
            await ctx.SaveChangesAsync();
        }

        var fingerprints = _db.Ledger.GetEntries("1.0.0").Select(e => e.Fingerprint).ToHashSet(StringComparer.Ordinal);
        Assert.NotEmpty(_db.ExecutedSql);
        foreach (var sql in _db.ExecutedSql)
        {
            var firstLine = sql.Split('\n')[0];
            Assert.StartsWith(CallSiteTagInterceptor.CommentPrefix + "fp=", firstLine, StringComparison.Ordinal);
            Assert.Contains(ExtractFingerprint(firstLine), fingerprints);
        }
    }

    [Fact]
    public void CommentDisabled_NonQueryUntouched()
    {
        using (var ctx = _db.Create("1.0.0", o => o.Comment(false).StackWalk(false)))
        {
            ctx.Blogs.Add(new Blog { Name = "delta", Rating = 1 });
            ctx.SaveChanges();
        }

        Assert.NotEmpty(_db.ExecutedSql);
        Assert.All(_db.ExecutedSql, s => Assert.StartsWith("INSERT INTO \"Blogs\"", s, StringComparison.Ordinal));
        Assert.DoesNotContain(_db.ExecutedSql, s => s.Contains("query-ledger:", StringComparison.Ordinal));
        Assert.Contains(_db.Ledger.GetEntries("1.0.0"), e => e.NormalizedSql.StartsWith("INSERT INTO \"Blogs\"", StringComparison.Ordinal));
    }

    private static int CountLedgerLines(string text) =>
        text.Split('\n').Count(line => line.StartsWith(CallSiteTagInterceptor.CommentPrefix, StringComparison.Ordinal));

    private static string ExtractFingerprint(string commentLine)
    {
        var start = commentLine.IndexOf("fp=", StringComparison.Ordinal) + 3;
        var end = commentLine.IndexOf(' ', start);
        return end < 0 ? commentLine[start..] : commentLine[start..end];
    }
}
