namespace EfCoreQueryTagLedger.Tests;

public sealed class MarkdownEscapingTests
{
    [Fact]
    public void Label_WithAngleBrackets_IsRenderedInsideCodeSpan()
    {
        var md = DiffFormatter.Markdown(AddedDiff("Program.cs#<Main>$", "Program.cs:3", "SELECT 1"));
        Assert.Contains("**`Program.cs:3 (Program.cs#<Main>$)`**", md, StringComparison.Ordinal);
    }

    [Fact]
    public void Label_WithBackticks_UsesLongerDelimiter()
    {
        var md = DiffFormatter.Markdown(AddedDiff("a.cs#f``g", "a.cs:1", "SELECT 1"));
        Assert.Contains("**```a.cs:1 (a.cs#f``g)```**", md, StringComparison.Ordinal);
    }

    [Fact]
    public void Sql_WithTripleBacktickIdentifier_GetsLongerFence()
    {
        const string sql = "SELECT \"a```b\" FROM \"t\"";
        var md = DiffFormatter.Markdown(AddedDiff("K", "f.cs:1", sql));
        Assert.Contains("````sql\n", md, StringComparison.Ordinal);
        Assert.Contains($"\n{sql}\n", md, StringComparison.Ordinal);
        Assert.Contains("\n````\n\n", md, StringComparison.Ordinal);
    }

    [Fact]
    public void Heading_WithBacktickInBuildLabel_IsBalanced()
    {
        var diff = new LedgerDiffResult("1.0`x", "1.1", [], 2);
        var md = DiffFormatter.Markdown(diff);
        Assert.StartsWith("## Query ledger: ``1.0`x`` -> `1.1`\n", md, StringComparison.Ordinal);
    }

    [Fact]
    public void NormalContent_StillUsesThreeBacktickFence()
    {
        var md = DiffFormatter.Markdown(AddedDiff("K", "f.cs:1", "SELECT 1"));
        Assert.Contains("```sql\n-- fp (hits: 1, first seen: a)\nSELECT 1\n```\n\n", md, StringComparison.Ordinal);
    }

    [Fact]
    public void Label_NewlineInSiteKey_DoesNotBreakLine()
    {
        var md = DiffFormatter.Markdown(AddedDiff("a.cs#x\nfoo", "a.cs:1", "SELECT 1"));
        Assert.Contains("**`a.cs:1 (a.cs#x foo)`**\n\n", md, StringComparison.Ordinal);
        Assert.DoesNotContain("x\nfoo", md, StringComparison.Ordinal);
    }

    private static LedgerDiffResult AddedDiff(string siteKey, string location, string sql)
    {
        var entry = new LedgerEntry("b", siteKey, location, "fp", sql, 1, "a");
        var change = new ShapeChange(ShapeChangeKind.Added, siteKey, location, [], [entry]);
        return new LedgerDiffResult("a", "b", [change], 0);
    }
}
