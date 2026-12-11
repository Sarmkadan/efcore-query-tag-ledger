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

        _db.Ledger.Flush();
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
    public void Builds_DoesNotModifyLedgerFile()
    {
        Seed();
        _db.Ledger.Flush();
        var before = File.ReadAllBytes(_db.LedgerPath);
        var stamp = File.GetLastWriteTimeUtc(_db.LedgerPath);

        var (code, _, _) = Run("builds", "--store", _db.LedgerPath);

        Assert.Equal(CliRunner.Success, code);
        Assert.Equal(before, File.ReadAllBytes(_db.LedgerPath));
        Assert.Equal(stamp, File.GetLastWriteTimeUtc(_db.LedgerPath));
    }

    [Fact]
    public void Diff_StoreIsNotSqlite_ReturnsLedgerError()
    {
        var store = Path.Combine(_db.Directory2, "notes.txt");
        File.WriteAllText(store, "not a database, just text padding to exceed header size .....");
        var (code, _, err) = Run("diff", "--store", store, "--from", "a", "--to", "b");
        Assert.Equal(CliRunner.LedgerError, code);
        Assert.Contains("is not a query ledger database", err, StringComparison.Ordinal);
        Assert.DoesNotContain("Usage:", err, StringComparison.Ordinal);
    }

    [Fact]
    public void Builds_EmptyFile_ReturnsLedgerErrorAndLeavesFileEmpty()
    {
        var store = Path.Combine(_db.Directory2, "empty.db");
        File.WriteAllBytes(store, []);
        var (code, _, _) = Run("builds", "--store", store);
        Assert.Equal(CliRunner.LedgerError, code);
        Assert.Equal(0, new FileInfo(store).Length);
    }

    [Fact]
    public void Diff_OutputIsDirectory_ReturnsLedgerError()
    {
        Seed();
        _db.Ledger.Flush();
        var (code, _, _) = Run("diff", "--store", _db.LedgerPath, "--from", "1.4.1", "--to", "1.4.2", "--output", _db.Directory2);
        Assert.Equal(CliRunner.LedgerError, code);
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

    [Fact]
    public void Diff_UnknownBuild_ListsKnownBuilds()
    {
        Seed();
        var (code, _, err) = Run("diff", "--store", _db.LedgerPath, "--from", "1.4.1", "--to", "9.9.9");
        Assert.Equal(CliRunner.UsageError, code);
        Assert.Contains("Build '9.9.9' not found", err, StringComparison.Ordinal);
        Assert.Contains("Known builds: 1.4.1, 1.4.2", err, StringComparison.Ordinal);
        Assert.DoesNotContain("Parameter", err, StringComparison.Ordinal);
    }

    [Fact]
    public void Show_UnknownBuild_IsUsageError()
    {
        Seed();
        var (code, output, _) = Run("show", "--store", _db.LedgerPath, "--build", "nope");
        Assert.Equal(CliRunner.UsageError, code);
        Assert.Empty(output);
    }

    [Fact]
    public void Show_KnownBuild_PrintsTabSeparatedEntry()
    {
        Seed();
        var (code, output, _) = Run("show", "--store", _db.LedgerPath, "--build", "1.4.1");
        Assert.Equal(CliRunner.Success, code);
        var line = Assert.Single(output.Split('\n', StringSplitOptions.RemoveEmptyEntries).Select(l => l.TrimEnd('\r')));
        var fields = line.Split('\t');
        Assert.Equal(4, fields.Length);
        Assert.StartsWith("Repo.cs:", fields[2], StringComparison.Ordinal);
        Assert.StartsWith("SELECT", fields[3], StringComparison.Ordinal);
    }

    [Fact]
    public void Diff_UnknownBuild_CaseTypo_SuggestsLabel()
    {
        using (var ctx = _db.Create("Release-1"))
        {
            _ = ctx.Blogs.OrderBy(b => b.Id).TagCallSite("Repo.cs", 1, "List").ToList();
        }

        _db.Ledger.Flush();
        var (code, _, err) = Run("diff", "--store", _db.LedgerPath, "--from", "Release-1", "--to", "release-1");
        Assert.Equal(CliRunner.UsageError, code);
        Assert.Contains("Did you mean 'Release-1'?", err, StringComparison.Ordinal);
    }

    [Fact]
    public void Diff_EmptyLedger_SaysNoBuilds()
    {
        var (code, _, err) = Run("diff", "--store", _db.LedgerPath, "--from", "a", "--to", "b");
        Assert.Equal(CliRunner.UsageError, code);
        Assert.Contains("The ledger has no builds yet.", err, StringComparison.Ordinal);
    }

    [Fact]
    public void Diff_ChangesWithoutFailFlag_ReturnsZero()
    {
        Seed();
        var (code, output, _) = Run("diff", "--store", _db.LedgerPath, "--from", "1.4.1", "--to", "1.4.2");
        Assert.Equal(CliRunner.Success, code);
        Assert.Contains("Repo.cs#List", output, StringComparison.Ordinal);
    }

    [Fact]
    public void Diff_FailOnChange_NoChanges_ReturnsZero()
    {
        Seed();
        var (code, output, _) = Run("diff", "--store", _db.LedgerPath, "--from", "1.4.1", "--to", "1.4.1", "--fail-on-change");
        Assert.Equal(CliRunner.Success, code);
        Assert.Contains("No query shape changes", output, StringComparison.Ordinal);
    }

    [Fact]
    public void Diff_TextFormat_WritesSummaryLine()
    {
        Seed();
        var (code, output, _) = Run("diff", "--store", _db.LedgerPath, "--from", "1.4.1", "--to", "1.4.2", "--format", "text");
        Assert.Equal(CliRunner.Success, code);
        Assert.StartsWith("Query ledger 1.4.1 -> 1.4.2: 0 added, 0 removed, 1 changed, 0 unchanged", output, StringComparison.Ordinal);
    }

    [Fact]
    public void Diff_WithOutput_PrintsOnlyWroteLine()
    {
        Seed();
        var artifact = Path.Combine(_db.Directory2, "report.md");
        var (code, output, _) = Run("diff", "--store", _db.LedgerPath, "--from", "1.4.1", "--to", "1.4.2", "--output", artifact);
        Assert.Equal(CliRunner.Success, code);
        Assert.Equal("Wrote 1 change(s) to " + artifact, output.Trim());
        Assert.DoesNotContain("###", output, StringComparison.Ordinal);
    }

    [Fact]
    public void Diff_UnknownFormat_IsUsageError()
    {
        Seed();
        var (code, output, err) = Run("diff", "--store", _db.LedgerPath, "--from", "1.4.1", "--to", "1.4.2", "--format", "xml");
        Assert.Equal(CliRunner.UsageError, code);
        Assert.Contains("Unknown format 'xml'", err, StringComparison.Ordinal);
        Assert.Empty(output);
    }

    [Fact]
    public void UnknownCommand_IsUsageError()
    {
        var (code, output, err) = Run("frobnicate");
        Assert.Equal(CliRunner.UsageError, code);
        Assert.Contains("Unknown command 'frobnicate'.", err, StringComparison.Ordinal);
        Assert.Empty(output);
    }

    [Fact]
    public void Errors_GoToStderrWithUsage_StdoutEmpty()
    {
        string[][] failing =
        [
            ["frobnicate"],
            ["diff", "--bogus"],
            ["diff", "--from"],
            ["diff", "--from", "--to", "b"],
            ["diff", "--fail-on-change=true"],
            ["diff", "--store", Path.Combine(_db.Directory2, "missing.db"), "--from", "a", "--to", "b"],
        ];

        foreach (var args in failing)
        {
            var (code, output, err) = Run(args);
            Assert.True(code == CliRunner.UsageError, $"exit code {code} for {string.Join(' ', args)}");
            Assert.StartsWith("error: ", err, StringComparison.Ordinal);
            Assert.Contains("Usage:", err, StringComparison.Ordinal);
            Assert.Empty(output);
        }
    }

    [Fact]
    public void Diff_UpperCaseCommand_Works()
    {
        Seed();
        var (code, output, _) = Run("DIFF", "--store", _db.LedgerPath, "--from", "1.4.1", "--to", "1.4.2", "--format", "text");
        Assert.Equal(CliRunner.Success, code);
        Assert.Contains("Query ledger 1.4.1 -> 1.4.2:", output, StringComparison.Ordinal);
    }
}
