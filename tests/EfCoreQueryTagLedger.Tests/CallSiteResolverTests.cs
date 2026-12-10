using System.Diagnostics;

namespace EfCoreQueryTagLedger.Tests;

public class CallSiteResolverTests
{
    [Fact]
    public void FromTag_ParsesFileLineAndMember()
    {
        var resolver = new CallSiteResolver(new QueryLedgerOptions());
        var site = resolver.FromTag("-- ledger-site: /src/app/Repo.cs|42|LoadAsync\n\nSELECT 1");
        Assert.Equal(new CallSite("Repo.cs", 42, "LoadAsync"), site);
        Assert.Equal("Repo.cs#LoadAsync", site!.Key);
        Assert.Equal("Repo.cs:42", site.Location);
    }

    [Fact]
    public void FromTag_RelativeToSourceRoot_KeepsSubdirectories()
    {
        var resolver = new CallSiteResolver(new QueryLedgerOptions().RelativeTo("C:\\build\\repo\\"));
        var site = resolver.FromTag("-- ledger-site: C:\\build\\repo\\src\\Data\\Repo.cs|7|Get\nSELECT 1");
        Assert.Equal("src/Data/Repo.cs", site!.File);
    }

    [Fact]
    public void FromTag_MultipleTags_LastWins()
    {
        var resolver = new CallSiteResolver(new QueryLedgerOptions());
        var site = resolver.FromTag("-- ledger-site: a.cs|1|Inner\n-- ledger-site: b.cs|2|Outer\nSELECT 1");
        Assert.Equal("b.cs", site!.File);
    }

    [Fact]
    public void Resolve_NoTagAndStackWalkDisabled_ReturnsNull()
    {
        var resolver = new CallSiteResolver(new QueryLedgerOptions().StackWalk(false));
        Assert.Null(resolver.Resolve("SELECT 1"));
    }

    [Fact]
    public void FromStack_SkipsFrameworkFramesAndFindsUserCode()
    {
        var resolver = new CallSiteResolver(new QueryLedgerOptions().IncludeNamespace("EfCoreQueryTagLedger.Tests"));
        var site = resolver.FromStack(new StackTrace(0, true));
        Assert.NotNull(site);
        Assert.Equal("CallSiteResolverTests.cs", site!.File);
        Assert.Equal(nameof(FromStack_SkipsFrameworkFramesAndFindsUserCode), site.Member);
    }

    [Fact]
    public void FromStack_IgnoredNamespace_IsSkipped()
    {
        var resolver = new CallSiteResolver(new QueryLedgerOptions()
            .IncludeNamespace("EfCoreQueryTagLedger.Tests")
            .IgnoreNamespace("EfCoreQueryTagLedger.Tests.CallSiteResolverTests"));
        var site = resolver.FromStack(new StackTrace(0, true));
        Assert.True(site is null || site.File != "CallSiteResolverTests.cs");
    }
}
