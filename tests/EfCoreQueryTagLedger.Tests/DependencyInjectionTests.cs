using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.Extensions.DependencyInjection;

namespace EfCoreQueryTagLedger.Tests;

/// <summary>
/// Registers the ledger through real <see cref="ServiceCollection"/> wiring and exercises scoped, pooled, factory
/// and parallel contexts against a file-based SQLite database, so each context gets its own connection.
/// </summary>
public sealed class DependencyInjectionTests : IDisposable
{
    private readonly string _directory = Path.Combine(Path.GetTempPath(), "qledger-tests", Guid.NewGuid().ToString("N"));

    private string DatabasePath => Path.Combine(_directory, "app.db");

    private string LedgerPath => Path.Combine(_directory, "ledger.db");

    private string ConnectionString => $"Data Source={DatabasePath}";

    public DependencyInjectionTests()
    {
        Directory.CreateDirectory(_directory);
        using var seed = new BlogContext(new DbContextOptionsBuilder<BlogContext>().UseSqlite(ConnectionString).Options);
        seed.Database.EnsureCreated();
        seed.Blogs.AddRange(
            new Blog { Name = "alpha", Rating = 5 },
            new Blog { Name = "beta", Rating = 3 },
            new Blog { Name = "gamma", Rating = 4 });
        seed.SaveChanges();
    }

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

    private ServiceCollection Services(string build) => ServicesWithLabel(build, LedgerPath);

    private ServiceCollection ServicesWithLabel(string build, string ledgerPath)
    {
        var services = new ServiceCollection();
        services.AddDbContext<BlogContext>(o => o.UseSqlite(ConnectionString)
            .UseQueryLedger(l => l.Store(ledgerPath).Build(build).StackWalk(false)));
        return services;
    }

    private static long HitsFor(QueryLedger ledger, string build, string siteKey) =>
        ledger.GetEntries(build).Where(e => e.SiteKey == siteKey).Sum(e => e.HitCount);

    private static long TotalHits(QueryLedger ledger, string build) =>
        ledger.GetEntries(build).Sum(e => e.HitCount);

    [Fact]
    public async Task AddDbContext_ScopedContexts_RecordThroughSharedLedger()
    {
        await using var provider = Services("di").BuildServiceProvider();

        for (var i = 0; i < 3; i++)
        {
            await using var scope = provider.CreateAsyncScope();
            var ctx = scope.ServiceProvider.GetRequiredService<BlogContext>();
            _ = ctx.Blogs.TagCallSite("Svc.cs", 1, "Load").ToList();
        }

        var ledger = QueryLedger.Shared(LedgerPath);
        Assert.Equal(3, HitsFor(ledger, "di", "Svc.cs#Load"));
    }

    [Fact]
    public async Task AddDbContextPool_ReusedContexts_StillRecordEveryQuery()
    {
        var services = new ServiceCollection();
        services.AddDbContextPool<BlogContext>(o => o.UseSqlite(ConnectionString)
            .UseQueryLedger(l => l.Store(LedgerPath).Build("pool").StackWalk(false)), poolSize: 1);
        await using var provider = services.BuildServiceProvider();

        var interceptors = new List<CallSiteTagInterceptor>();
        for (var i = 0; i < 5; i++)
        {
            await using var scope = provider.CreateAsyncScope();
            await using var ctx = scope.ServiceProvider.GetRequiredService<BlogContext>();
            interceptors.Add(ctx.GetService<IDbContextOptions>().FindExtension<CoreOptionsExtension>()!.Interceptors!
                .OfType<CallSiteTagInterceptor>().Single());
            _ = await ctx.Blogs.TagCallSite("Svc.cs", 2, "Pooled").ToListAsync();
        }

        Assert.All(interceptors, i => Assert.True(ReferenceEquals(interceptors[0], i)));

        var ledger = QueryLedger.Shared(LedgerPath);
        Assert.Equal(5, HitsFor(ledger, "pool", "Svc.cs#Pooled"));
    }

    [Fact]
    public async Task AddDbContextFactory_ParallelContexts_ExactHitCounts()
    {
        var services = new ServiceCollection();
        services.AddDbContextFactory<BlogContext>(o => o.UseSqlite(ConnectionString)
            .UseQueryLedger(l => l.Store(LedgerPath).Build("factory").StackWalk(false)));
        await using var provider = services.BuildServiceProvider();
        var factory = provider.GetRequiredService<IDbContextFactory<BlogContext>>();

        Parallel.For(0, 8, worker =>
        {
            using var ctx = factory.CreateDbContext();
            for (var q = 0; q < 25; q++)
            {
                _ = ctx.Blogs.TagCallSite("Svc.cs", 3, "Parallel").ToList();
            }
        });

        var ledger = QueryLedger.Shared(LedgerPath);
        Assert.Equal(200, HitsFor(ledger, "factory", "Svc.cs#Parallel"));
    }

    [Fact]
    public async Task AsyncParallel_ToListAsync_ExactHitCounts()
    {
        var services = new ServiceCollection();
        services.AddDbContextFactory<BlogContext>(o => o.UseSqlite(ConnectionString)
            .UseQueryLedger(l => l.Store(LedgerPath).Build("async").StackWalk(false)));
        await using var provider = services.BuildServiceProvider();
        var factory = provider.GetRequiredService<IDbContextFactory<BlogContext>>();

        var tasks = Enumerable.Range(0, 8).Select(async worker =>
        {
            await using var ctx = await factory.CreateDbContextAsync();
            for (var q = 0; q < 25; q++)
            {
                _ = await ctx.Blogs.TagCallSite("Svc.cs", 4, "AsyncParallel").ToListAsync();
            }
        });
        await Task.WhenAll(tasks);

        var ledger = QueryLedger.Shared(LedgerPath);
        Assert.Equal(200, HitsFor(ledger, "async", "Svc.cs#AsyncParallel"));
    }

    [Fact]
    public async Task TwoSites_ParallelWritersKeepSeparateCounts()
    {
        var services = new ServiceCollection();
        services.AddDbContextFactory<BlogContext>(o => o.UseSqlite(ConnectionString)
            .UseQueryLedger(l => l.Store(LedgerPath).Build("sites").StackWalk(false)));
        await using var provider = services.BuildServiceProvider();
        var factory = provider.GetRequiredService<IDbContextFactory<BlogContext>>();

        var first = Task.Run(() =>
        {
            using var ctx = factory.CreateDbContext();
            for (var q = 0; q < 100; q++)
            {
                _ = ctx.Blogs.TagCallSite("Left.cs", 1, "Read").ToList();
            }
        });
        var second = Task.Run(() =>
        {
            using var ctx = factory.CreateDbContext();
            for (var q = 0; q < 50; q++)
            {
                _ = ctx.Blogs.TagCallSite("Right.cs", 1, "Read").ToList();
            }
        });
        await Task.WhenAll(first, second);

        var ledger = QueryLedger.Shared(LedgerPath);
        Assert.Equal(100, HitsFor(ledger, "sites", "Left.cs#Read"));
        Assert.Equal(50, HitsFor(ledger, "sites", "Right.cs#Read"));
    }

    [Fact]
    public async Task DifferentBuildLabels_InTwoProviders_StaySeparate()
    {
        await using var providerA = ServicesWithLabel("a", LedgerPath).BuildServiceProvider();
        await using var providerB = ServicesWithLabel("b", LedgerPath).BuildServiceProvider();

        using (var scope = providerA.CreateScope())
        {
            var ctx = scope.ServiceProvider.GetRequiredService<BlogContext>();
            for (var q = 0; q < 4; q++)
            {
                _ = ctx.Blogs.TagCallSite("Svc.cs", 5, "Labels").ToList();
            }
        }

        using (var scope = providerB.CreateScope())
        {
            var ctx = scope.ServiceProvider.GetRequiredService<BlogContext>();
            for (var q = 0; q < 6; q++)
            {
                _ = ctx.Blogs.TagCallSite("Svc.cs", 5, "Labels").ToList();
            }
        }

        var ledger = QueryLedger.Shared(LedgerPath);
        Assert.Same(ledger, QueryLedger.Shared(LedgerPath));
        Assert.Equal(4, TotalHits(ledger, "a"));
        Assert.Equal(6, TotalHits(ledger, "b"));
    }
}
