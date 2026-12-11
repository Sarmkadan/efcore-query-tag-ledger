using System.Globalization;
using Microsoft.EntityFrameworkCore;

namespace EfCoreQueryTagLedger.Tests;

public sealed class ComposedTagTests : IDisposable
{
    private readonly TestDb _db = new();

    public void Dispose() => _db.Dispose();

    // A shared repository method that tags its own call site.
    private static IQueryable<Blog> Base(BlogContext ctx) => ctx.Blogs.TagCallSite("Repo.cs", 5, "Base");

    [Fact]
    public async Task InnerThenOuterTag_OuterCallSiteWins()
    {
        await using (var ctx = _db.Create("1.0.0"))
        {
            _ = await Base(ctx).Where(b => b.Rating > 1).TagCallSite("Svc.cs", 9, "Handler").ToListAsync();
        }

        var entry = Assert.Single(_db.Ledger.GetEntries("1.0.0"));
        Assert.Equal("Svc.cs#Handler", entry.SiteKey);
    }

    [Fact]
    public void TagAppliedBeforeWhere_StillResolves()
    {
        using (var ctx = _db.Create("1.0.0"))
        {
            _ = ctx.Blogs.TagCallSite("Svc.cs", 12, "Ordered").Where(b => b.Rating > 1).OrderBy(b => b.Name).ToList();
        }

        var entry = Assert.Single(_db.Ledger.GetEntries("1.0.0"));
        Assert.Equal("Svc.cs#Ordered", entry.SiteKey);
    }

    [Fact]
    public void UserTagWith_AlongsideCallSiteTag_DoesNotBreakResolution()
    {
        using (var ctx = _db.Create("1.0.0"))
        {
            _ = ctx.Blogs.TagWith("plain note").TagCallSite("A.cs", 1, "M").ToList();
            _ = ctx.Blogs.TagCallSite("B.cs", 2, "N").TagWith("plain note").ToList();
        }

        var entries = _db.Ledger.GetEntries("1.0.0").Select(e => e.SiteKey).OrderBy(k => k, StringComparer.Ordinal).ToList();
        var expected = new List<string> { "A.cs#M", "B.cs#N" };
        Assert.Equal(expected, entries);
        Assert.Contains(_db.ExecutedSql, s => s.Contains("-- plain note", StringComparison.Ordinal));
    }

    [Fact]
    public async Task ExecutedSql_ContainsBothHeaderLines()
    {
        await using (var ctx = _db.Create("1.0.0"))
        {
            _ = await Base(ctx).Where(b => b.Rating > 1).TagCallSite("Svc.cs", 9, "Handler").ToListAsync();
        }

        var sql = Assert.Single(_db.ExecutedSql);
        Assert.StartsWith(CallSiteTagInterceptor.CommentPrefix, sql, StringComparison.Ordinal);
        Assert.Contains("-- ledger-site: Repo.cs|5|Base", sql, StringComparison.Ordinal);
        Assert.Contains("-- ledger-site: Svc.cs|9|Handler", sql, StringComparison.Ordinal);
    }

    [Fact]
    public void SameShapeDifferentTagLine_SameFingerprint()
    {
        using (var ctx = _db.Create("1.0.0"))
        {
            _ = ctx.Blogs.Where(b => b.Rating > 1).TagCallSite("Svc.cs", 9, "Handler").ToList();
            _ = ctx.Blogs.Where(b => b.Rating > 1).TagCallSite("Svc.cs", 90, "Handler").ToList();
        }

        var entry = Assert.Single(_db.Ledger.GetEntries("1.0.0"));
        Assert.Equal("Svc.cs#Handler", entry.SiteKey);
        Assert.Equal(2, _db.ExecutedSql.Count);
        var fingerprint = entry.Fingerprint;
        Assert.All(_db.ExecutedSql, s => Assert.Contains("fp=" + fingerprint, s, StringComparison.Ordinal));
    }

    [Fact]
    public void FormatTag_EmptyMember_UsesQuestionMark()
    {
        Assert.Equal("ledger-site: a.cs|3|?", QueryableCallSiteExtensions.FormatTag("a.cs", 3, string.Empty));
    }

    [Fact]
    public void FormatTag_NewlinesInPath_AreReplacedBySpace()
    {
        Assert.Equal("ledger-site: a  b c.cs|1|M", QueryableCallSiteExtensions.FormatTag("a\r\nb\nc.cs", 1, "M"));
    }

    [Fact]
    public void FormatTag_LineNumberIsInvariantUnderArabicCulture()
    {
        CultureInfo arabic;
        try
        {
            arabic = new CultureInfo("ar-SA");
        }
        catch (CultureNotFoundException)
        {
            return;
        }

        var original = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = arabic;
            var tag = QueryableCallSiteExtensions.FormatTag("a.cs", 1234, "M");
            Assert.Contains("|1234|", tag, StringComparison.Ordinal);
        }
        finally
        {
            CultureInfo.CurrentCulture = original;
        }
    }

    [Fact]
    public void TagCallSite_NullSource_Throws()
    {
        IQueryable<Blog> source = null!;
        Assert.Throws<ArgumentNullException>(() => source.TagCallSite());
    }
}
