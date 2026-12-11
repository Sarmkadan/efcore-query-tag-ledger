namespace EfCoreQueryTagLedger.Tests;

public sealed class LedgerSelfHealingTests : IDisposable
{
    private readonly string _directory = Path.Combine(Path.GetTempPath(), "qledger-tests", Guid.NewGuid().ToString("N"));

    public LedgerSelfHealingTests() => Directory.CreateDirectory(_directory);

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
    public void SharedLedger_FileDeleted_RecreatesSchemaOnNextRecord()
    {
        var ledger = QueryLedger.Shared(LedgerPath);
        ledger.Record("a", null, "f1", "SELECT ?");
        ledger.Flush();

        File.Delete(LedgerPath);

        ledger.Record("b", null, "f1", "SELECT ?");

        Assert.Equal(["b"], ledger.GetBuilds());
        var entry = Assert.Single(ledger.GetEntries("b"));
        Assert.Equal(1, entry.HitCount);
    }

    [Fact]
    public void Ledger_FileReplacedByEmptyFile_Recovers()
    {
        var ledger = QueryLedger.Shared(LedgerPath);
        ledger.Record("a", null, "f1", "SELECT ?");
        ledger.Flush();

        File.WriteAllBytes(LedgerPath, []);

        ledger.Record("x", null, "f2", "SELECT ?");

        Assert.Contains("x", ledger.GetBuilds());
    }

    [Fact]
    public void Ledger_ReadAfterDeletion_ReturnsEmptyNotThrows()
    {
        var ledger = QueryLedger.Shared(LedgerPath);
        ledger.Record("a", null, "f1", "SELECT ?");
        ledger.Flush();

        File.Delete(LedgerPath);

        Assert.Empty(ledger.GetBuilds());
    }
}
