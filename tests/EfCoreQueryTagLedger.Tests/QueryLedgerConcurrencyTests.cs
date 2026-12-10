using Microsoft.Data.Sqlite;

namespace EfCoreQueryTagLedger.Tests;

public sealed class QueryLedgerConcurrencyTests : IDisposable
{
    private readonly string _directory = Path.Combine(Path.GetTempPath(), "qledger-tests", Guid.NewGuid().ToString("N"));

    public QueryLedgerConcurrencyTests() => Directory.CreateDirectory(_directory);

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
    public void Ledger_UsesWalJournalMode()
    {
        using var ledger = new QueryLedger(LedgerPath);
        ledger.Flush();

        using var connection = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = LedgerPath }.ToString());
        connection.Open();
        using var cmd = connection.CreateCommand();
        cmd.CommandText = "PRAGMA journal_mode;";
        Assert.Equal("wal", (string?)cmd.ExecuteScalar());
    }

    [Fact]
    public void Flush_MakesRecordsVisibleToOtherInstances()
    {
        using var writer = new QueryLedger(LedgerPath);
        writer.Record("1.0.0", new CallSite("Repo.cs", 10, "Load"), "fp-1", "SELECT 1");
        writer.Flush();

        using var reader = new QueryLedger(LedgerPath);
        var entry = Assert.Single(reader.GetEntries("1.0.0"));
        Assert.Equal(1, entry.HitCount);
        Assert.Equal("Repo.cs#Load", entry.SiteKey);
    }

    [Fact]
    public void Dispose_FlushesPendingRecords()
    {
        var writer = new QueryLedger(LedgerPath);
        for (var i = 0; i < 250; i++)
        {
            writer.Record("1.0.0", null, "fp-d", "SELECT 2");
        }

        writer.Dispose();

        using var reader = new QueryLedger(LedgerPath);
        Assert.Equal(250, Assert.Single(reader.GetEntries("1.0.0")).HitCount);
    }

    [Fact]
    public void Record_AfterDispose_Throws()
    {
        var ledger = new QueryLedger(LedgerPath);
        ledger.Dispose();

        Assert.Throws<ObjectDisposedException>(() => ledger.Record("1.0.0", null, "fp-x", "SELECT 3"));
    }

    [Fact]
    public async Task DisposeAsync_FlushesPendingRecords()
    {
        var writer = new QueryLedger(LedgerPath);
        writer.Record("1.0.0", null, "fp-a", "SELECT 4");
        await writer.DisposeAsync();

        using var reader = new QueryLedger(LedgerPath);
        Assert.Single(reader.GetEntries("1.0.0"));
    }

    [Fact]
    public void ConcurrentRecords_FromEightThreads_CountExactly()
    {
        const int threads = 8;
        const int hitsPerThread = 500;
        using var ledger = new QueryLedger(LedgerPath);

        Parallel.For(0, threads, new ParallelOptions { MaxDegreeOfParallelism = threads }, t =>
        {
            var site = new CallSite("Worker.cs", 1, "Run" + t);
            for (var i = 0; i < hitsPerThread; i++)
            {
                ledger.Record("2.0.0", site, "fp-" + t, "SELECT " + t);
            }
        });
        ledger.Flush();

        var entries = ledger.GetEntries("2.0.0");
        Assert.Equal(threads, entries.Count);
        Assert.All(entries, e => Assert.Equal(hitsPerThread, e.HitCount));
        Assert.Equal(threads * hitsPerThread, entries.Sum(e => e.HitCount));
    }

    [Fact]
    public void TwoInstancesOnSameFile_DoNotLoseWrites()
    {
        const int hitsPerInstance = 1_000;
        using var first = new QueryLedger(LedgerPath);
        using var second = new QueryLedger(LedgerPath);

        Parallel.ForEach(new[] { first, second }, new ParallelOptions { MaxDegreeOfParallelism = 2 }, ledger =>
        {
            for (var i = 0; i < hitsPerInstance; i++)
            {
                ledger.Record("3.0.0", new CallSite("Shared.cs", 1, "Hot"), "fp-shared", "SELECT 5");
            }

            ledger.Flush();
        });

        using var reader = new QueryLedger(LedgerPath);
        var entry = Assert.Single(reader.GetEntries("3.0.0"));
        Assert.Equal(2 * hitsPerInstance, entry.HitCount);
    }

    [Fact]
    public void ResetBuild_AfterBufferedRecords_StartsFromZero()
    {
        using var ledger = new QueryLedger(LedgerPath);
        for (var i = 0; i < 10; i++)
        {
            ledger.Record("4.0.0", null, "fp-r", "SELECT 6");
        }

        ledger.ResetBuild("4.0.0");
        Assert.Empty(ledger.GetEntries("4.0.0"));

        ledger.Record("4.0.0", null, "fp-r", "SELECT 6");
        Assert.Equal(1, Assert.Single(ledger.GetEntries("4.0.0")).HitCount);
    }
}
