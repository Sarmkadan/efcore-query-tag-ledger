using Microsoft.Data.Sqlite;
using System.Data.Common;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;

namespace EfCoreQueryTagLedger.Tests;

public sealed class Blog
{
    public int Id { get; set; }

    public string Name { get; set; } = string.Empty;

    public int Rating { get; set; }
}

public sealed class BlogContext(DbContextOptions<BlogContext> options) : DbContext(options)
{
    public DbSet<Blog> Blogs => Set<Blog>();
}

/// <summary>
/// A temporary ledger file plus an in-memory SQLite database seeded with a few blogs.
/// </summary>
public sealed class TestDb : IDisposable
{
    private readonly SqliteConnection _connection;
    private readonly string _directory;

    public TestDb()
    {
        _directory = Path.Combine(Path.GetTempPath(), "qledger-tests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_directory);
        LedgerPath = Path.Combine(_directory, "ledger.db");
        Ledger = new QueryLedger(LedgerPath);
        _connection = new SqliteConnection("Data Source=:memory:");
        _connection.Open();
        using var ctx = CreatePlain();
        ctx.Database.EnsureCreated();
        ctx.Blogs.AddRange(
            new Blog { Name = "alpha", Rating = 5 },
            new Blog { Name = "beta", Rating = 3 },
            new Blog { Name = "gamma", Rating = 4 });
        ctx.SaveChanges();
    }

    public string LedgerPath { get; }

    public string Directory2 => _directory;

    public QueryLedger Ledger { get; }

    public List<string> ExecutedSql { get; } = [];

    public BlogContext Create(string build, Action<QueryLedgerOptions>? configure = null)
    {
        var builder = new DbContextOptionsBuilder<BlogContext>()
            .UseSqlite(_connection)
            .UseQueryLedger(Ledger, o =>
            {
                o.Build(build);
                configure?.Invoke(o);
            })
            .AddInterceptors(new RecordingInterceptor(ExecutedSql));
        return new BlogContext(builder.Options);
    }

    public BlogContext CreatePlain() =>
        new(new DbContextOptionsBuilder<BlogContext>().UseSqlite(_connection).Options);

    public void Dispose()
    {
        Ledger.Dispose();
        _connection.Dispose();
        try
        {
            Directory.Delete(_directory, true);
        }
        catch (IOException)
        {
        }
    }
}

/// <summary>
/// Captures the final command text after the ledger interceptor has run.
/// </summary>
public sealed class RecordingInterceptor(List<string> sink) : DbCommandInterceptor
{
    public override InterceptionResult<DbDataReader> ReaderExecuting(DbCommand command, CommandEventData eventData, InterceptionResult<DbDataReader> result)
    {
        sink.Add(command.CommandText);
        return result;
    }

    public override ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(DbCommand command, CommandEventData eventData, InterceptionResult<DbDataReader> result, CancellationToken cancellationToken = default)
    {
        sink.Add(command.CommandText);
        return ValueTask.FromResult(result);
    }

    public override InterceptionResult<object> ScalarExecuting(DbCommand command, CommandEventData eventData, InterceptionResult<object> result)
    {
        sink.Add(command.CommandText);
        return result;
    }

    public override ValueTask<InterceptionResult<object>> ScalarExecutingAsync(DbCommand command, CommandEventData eventData, InterceptionResult<object> result, CancellationToken cancellationToken = default)
    {
        sink.Add(command.CommandText);
        return ValueTask.FromResult(result);
    }

    public override InterceptionResult<int> NonQueryExecuting(DbCommand command, CommandEventData eventData, InterceptionResult<int> result)
    {
        sink.Add(command.CommandText);
        return result;
    }

    public override ValueTask<InterceptionResult<int>> NonQueryExecutingAsync(DbCommand command, CommandEventData eventData, InterceptionResult<int> result, CancellationToken cancellationToken = default)
    {
        sink.Add(command.CommandText);
        return ValueTask.FromResult(result);
    }
}
