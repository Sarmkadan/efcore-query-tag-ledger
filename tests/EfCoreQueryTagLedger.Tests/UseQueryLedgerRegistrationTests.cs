using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;

namespace EfCoreQueryTagLedger.Tests;

public sealed class UseQueryLedgerRegistrationTests : IDisposable
{
    private readonly string _directory = Path.Combine(Path.GetTempPath(), "qledger-tests", Guid.NewGuid().ToString("N"));

    private string StorePath => Path.Combine(_directory, "nested", "ledger.db");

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

    [Fact]
    public void Enabled_False_CreatesNoFileAndNoInterceptor()
    {
        var builder = new DbContextOptionsBuilder<BlogContext>().UseQueryLedger(o => o.Store(StorePath).Enabled(false));

        Assert.False(File.Exists(StorePath));
        Assert.False(Directory.Exists(Path.GetDirectoryName(StorePath)));
        Assert.Equal(0, CountLedgerInterceptors(builder));
    }

    [Fact]
    public void Enabled_False_QueriesAreNotCommented()
    {
        using var connection = new SqliteConnection("Data Source=:memory:");
        connection.Open();
        using (var setup = new BlogContext(new DbContextOptionsBuilder<BlogContext>().UseSqlite(connection).Options))
        {
            setup.Database.EnsureCreated();
            setup.Blogs.Add(new Blog { Name = "alpha", Rating = 5 });
            setup.SaveChanges();
        }

        var executedSql = new List<string>();
        var builder = new DbContextOptionsBuilder<BlogContext>()
            .UseSqlite(connection)
            .UseQueryLedger(o => o.Store(StorePath).Enabled(false))
            .AddInterceptors(new RecordingInterceptor(executedSql));

        using (var ctx = new BlogContext(builder.Options))
        {
            _ = ctx.Blogs.TagCallSite().ToList();
        }

        Assert.NotEmpty(executedSql);
        Assert.DoesNotContain(executedSql, s => s.Contains("query-ledger:", StringComparison.Ordinal));
    }

    [Fact]
    public void Enabled_True_Default_StillWorks()
    {
        var builder = new DbContextOptionsBuilder<BlogContext>().UseQueryLedger(o => o.Store(StorePath));

        Assert.True(File.Exists(StorePath));
        Assert.Equal(1, CountLedgerInterceptors(builder));
    }

    [Fact]
    public void CalledTwice_Throws_InvalidOperation()
    {
        var builder = new DbContextOptionsBuilder().UseQueryLedger(o => o.Store(StorePath));

        var ex = Assert.Throws<InvalidOperationException>(() => builder.UseQueryLedger(o => o.Store(StorePath)));
        Assert.Equal("UseQueryLedger was already called on this DbContextOptionsBuilder. Configure the ledger once.", ex.Message);
        Assert.Equal(1, CountLedgerInterceptors(builder));
    }

    [Fact]
    public void CalledTwice_GenericOverload_Throws()
    {
        var builder = new DbContextOptionsBuilder<BlogContext>().UseQueryLedger(o => o.Store(StorePath));

        Assert.Throws<InvalidOperationException>(() => builder.UseQueryLedger(o => o.Store(StorePath)));
    }

    [Fact]
    public void DisabledThenEnabled_DoesNotThrow()
    {
        var builder = new DbContextOptionsBuilder<BlogContext>()
            .UseQueryLedger(o => o.Store(StorePath).Enabled(false))
            .UseQueryLedger(o => o.Store(StorePath).Enabled(true));

        Assert.Equal(1, CountLedgerInterceptors(builder));
    }

    [Fact]
    public void ExplicitLedgerOverload_Disabled_AddsNothing()
    {
        using var ledger = new QueryLedger(StorePath);
        var builder = new DbContextOptionsBuilder<BlogContext>().UseQueryLedger(ledger, o => o.Enabled(false));

        Assert.Equal(0, CountLedgerInterceptors(builder));
    }

    [Fact]
    public void Enabled_FromEnvironmentCondition()
    {
        var builder = new DbContextOptionsBuilder<BlogContext>()
            .UseQueryLedger(o => o.Store(StorePath).Enabled(Environment.GetEnvironmentVariable("QLEDGER_TEST_ON") == "1"));

        Assert.Equal(0, CountLedgerInterceptors(builder));
        Assert.False(File.Exists(StorePath));
    }

    private static int CountLedgerInterceptors(DbContextOptionsBuilder builder) =>
        builder.Options.FindExtension<CoreOptionsExtension>()?.Interceptors?.OfType<CallSiteTagInterceptor>().Count() ?? 0;
}
