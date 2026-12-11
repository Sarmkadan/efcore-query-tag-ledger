using EfCoreQueryTagLedger.Cli;

namespace EfCoreQueryTagLedger.Tests;

public sealed class CliTests : IDisposable
{
    private readonly TestDb _db = new();

    public void Dispose() => _db.Dispose();

    private static (int Code, string Out, string Err) Run(params string[] args)
    {
        using var stdout = new StringWriter();
        using var stderr = new StringWriter();
        var code = CliRunner.Run(args, stdout, stderr);
        return (code, stdout.ToString(), stderr.ToString());
    }

    private void Seed()
    {
        using (var ctx = _db.Create("1.4.1"))
        {
            _ = ctx.Blogs.OrderBy(b => b.Id).TagCallSite("Repo.cs", 1, "List").ToList();
        }

        using (var ctx = _db.Create("1.4.2"))
        {
            _ = ctx.Blogs.OrderBy(b => b.Name).TagCallSite("Repo.cs", 1, "List").ToList();
        }
    }

    [Fact]
    public void Diff_Markdown_WritesToStdout()
    {
        Seed();
        var (code, output, _) = Run("diff", "--store", _db.LedgerPath, "--from", "1.4.1", "--to", "1.4.2", "--format", "markdown");
        Assert.Equal(CliRunner.Success, code);
        Assert.Contains("### Changed", output, StringComparison.Ordinal);
    }

    [Fact]
    public void Diff_FailOnChange_ReturnsOneAndWritesArtifact()
    {
        Seed();
        var artifact = Path.Combine(_db.Directory2, "out", "pr-comment.md");
        var (code, _, _) = Run("diff", "--db", _db.LedgerPath, "--from", "1.4.1", "--to", "1.4.2", "--output", artifact, "--fail-on-change");
        Assert.Equal(CliRunner.ChangesFound, code);
        Assert.Contains("Repo.cs#List", File.ReadAllText(artifact), StringComparison.Ordinal);
    }

    [Fact]
    public void Diff_MissingTo_IsUsageError()
    {
        Seed();
        var (code, _, err) = Run("diff", "--store", _db.LedgerPath, "--from", "1.4.1");
        Assert.Equal(CliRunner.UsageError, code);
        Assert.Contains("--from and --to", err, StringComparison.Ordinal);
    }

    [Fact]
    public void Diff_MissingStore_IsUsageError()
    {
        var (code, _, err) = Run("diff", "--store", Path.Combine(_db.Directory2, "nope.db"), "--from", "a", "--to", "b");
        Assert.Equal(CliRunner.UsageError, code);
        Assert.Contains("does not exist", err, StringComparison.Ordinal);
    }

    [Fact]
    public void Builds_ListsBuildsWithShapeCounts()
    {
        Seed();
        var (code, output, _) = Run("builds", "--store", _db.LedgerPath);
        Assert.Equal(CliRunner.Success, code);
        Assert.Equal(["1.4.1\t1 shapes", "1.4.2\t1 shapes"], output.Split('\n', StringSplitOptions.RemoveEmptyEntries).Select(l => l.TrimEnd('\r')));
    }

    [Fact]
    public void UnknownOption_IsUsageError()
    {
        Assert.Equal(CliRunner.UsageError, Run("diff", "--bogus").Code);
        Assert.Equal(CliRunner.UsageError, Run().Code);
    }

    [Theory]
    [InlineData("--help")]
    [InlineData("-h")]
    [InlineData("help")]
    public void Help_LongFlag_PrintsUsageToStdoutAndReturnsZero(string flag)
    {
        var (code, output, err) = Run(flag);
        Assert.Equal(CliRunner.Success, code);
        Assert.Contains("Usage:", output, StringComparison.Ordinal);
        Assert.Empty(err);
    }

    [Fact]
    public void Help_AfterCommand_PrintsUsage()
    {
        var (code, output, _) = Run("diff", "--help");
        Assert.Equal(CliRunner.Success, code);
        Assert.Contains("Usage:", output, StringComparison.Ordinal);
    }

    [Fact]
    public void Diff_EqualsSyntax_Works()
    {
        Seed();
        var (code, output, _) = Run("diff", "--store=" + _db.LedgerPath, "--from=1.4.1", "--to=1.4.2", "--format=text");
        Assert.Equal(CliRunner.Success, code);
        Assert.StartsWith("Query ledger 1.4.1 -> 1.4.2:", output, StringComparison.Ordinal);
    }

    [Fact]
    public void EqualsSyntax_EmptyValue_IsUsageError()
    {
        var (code, _, err) = Run("diff", "--from=");
        Assert.Equal(CliRunner.UsageError, code);
        Assert.Contains("requires a value", err, StringComparison.Ordinal);
    }

    [Fact]
    public void EqualsSyntax_OnFlag_IsUsageError()
    {
        var (code, _, err) = Run("diff", "--fail-on-change=true");
        Assert.Equal(CliRunner.UsageError, code);
        Assert.Contains("does not take a value", err, StringComparison.Ordinal);
    }
}
