using System.Globalization;

namespace EfCoreQueryTagLedger.Tests;

public sealed class DiffFormatterTests
{
    [Fact]
    public void Text_WithAllKinds_UsesMarkersAndIndentedShapes()
    {
        var before = new[]
        {
            Entry("a", "O.cs#Old", "O.cs:1", "f0", "SELECT f0"),
            Entry("a", "R.cs#Run", "R.cs:1", "f1", "SELECT f1"),
        };
        var after = new[]
        {
            Entry("b", "N.cs#New", "N.cs:1", "f3", "SELECT f3"),
            Entry("b", "R.cs#Run", "R.cs:1", "f2", "SELECT f2"),
        };

        var text = DiffFormatter.Text(LedgerDiff.Compare("a", before, "b", after));
        var lines = text.Split('\n');

        Assert.Equal("Query ledger a -> b: 1 added, 1 removed, 1 changed, 0 unchanged", lines[0]);
        var added = Array.IndexOf(lines, "+ N.cs:1 (N.cs#New)");
        var removed = Array.IndexOf(lines, "- O.cs:1 (O.cs#Old)");
        var changed = Array.IndexOf(lines, "~ R.cs:1 (R.cs#Run)");
        Assert.True(added >= 0, text);
        Assert.True(removed > added, text);
        Assert.True(changed > removed, text);
        Assert.Equal("    before [f1] SELECT f1", lines[changed + 1]);
        Assert.Equal("    after  [f2] SELECT f2", lines[changed + 2]);
    }

    [Fact]
    public void Markdown_NoChanges_HasHeadingAndSentenceOnly()
    {
        var before = new[] { Entry("a", "K1", "K1:1", "f1", "SELECT 1"), Entry("a", "K2", "K2:1", "f2", "SELECT 2") };
        var after = new[] { Entry("b", "K1", "K1:1", "f1", "SELECT 1"), Entry("b", "K2", "K2:1", "f2", "SELECT 2") };

        var md = DiffFormatter.Markdown(LedgerDiff.Compare("a", before, "b", after));

        Assert.Equal("## Query ledger: `a` -> `b`\n\nNo query shape changes (2 unchanged call sites).\n", md);
    }

    [Theory]
    [InlineData("md")]
    [InlineData("MD")]
    [InlineData("Markdown")]
    public void Format_MarkdownAliasesAndCase_AreAccepted(string format)
    {
        var diff = SampleDiff();
        Assert.Equal(DiffFormatter.Markdown(diff), DiffFormatter.Format(diff, format));
    }

    [Theory]
    [InlineData("txt")]
    [InlineData("TEXT")]
    [InlineData("Text")]
    public void Format_TextAliasesAndCase_AreAccepted(string format)
    {
        var diff = SampleDiff();
        Assert.Equal(DiffFormatter.Text(diff), DiffFormatter.Format(diff, format));
    }

    [Fact]
    public void Label_UntaggedSite_PrintsKeyOnly()
    {
        var diff = LedgerDiff.Compare("a", [], "b", [Entry("b", "sql:abc", "", "abc", "SELECT 1")]);

        var md = DiffFormatter.Markdown(diff);
        var text = DiffFormatter.Text(diff);

        Assert.Contains("**`sql:abc`**", md, StringComparison.Ordinal);
        Assert.Contains("\n+ sql:abc\n", "\n" + text, StringComparison.Ordinal);
        Assert.DoesNotContain("sql:abc (", md, StringComparison.Ordinal);
        Assert.DoesNotContain("sql:abc (", text, StringComparison.Ordinal);
    }

    [Fact]
    public void Markdown_Block_ShowsHitsAndFirstSeen()
    {
        var diff = LedgerDiff.Compare("a", [], "b", [Entry("b", "K#m", "K.cs:1", "f1", "SELECT 1", 1234567, "0.9.0")]);

        var md = DiffFormatter.Markdown(diff);

        Assert.Contains("-- f1 (hits: 1234567, first seen: 0.9.0)", md, StringComparison.Ordinal);
    }

    [Fact]
    public void Markdown_OnlyAdded_OmitsOtherSections()
    {
        var diff = LedgerDiff.Compare("a", [], "b", [Entry("b", "K#m", "K.cs:1", "f1", "SELECT 1")]);

        var md = DiffFormatter.Markdown(diff);

        Assert.Contains("### Added", md, StringComparison.Ordinal);
        Assert.DoesNotContain("### Removed", md, StringComparison.Ordinal);
        Assert.DoesNotContain("### Changed", md, StringComparison.Ordinal);
        Assert.DoesNotContain("Before:", md, StringComparison.Ordinal);
    }

    [Fact]
    public void Markdown_Changed_HasBeforeAndAfterInOrder()
    {
        var diff = LedgerDiff.Compare(
            "a",
            [Entry("a", "R#Run", "R.cs:1", "f1", "SELECT f1")],
            "b",
            [Entry("b", "R#Run", "R.cs:1", "f2", "SELECT f2")]);

        var md = DiffFormatter.Markdown(diff);

        var before = md.IndexOf("Before:", StringComparison.Ordinal);
        var after = md.IndexOf("After:", StringComparison.Ordinal);
        Assert.True(before >= 0, md);
        Assert.True(after > before, md);
    }

    [Fact]
    public void Format_IsCultureInvariant()
    {
        var original = CultureInfo.CurrentCulture;
        CultureInfo.CurrentCulture = new CultureInfo("de-DE");
        try
        {
            var diff = LedgerDiff.Compare("a", [], "b", [Entry("b", "K#m", "K.cs:1", "f1", "SELECT 1", 1234567, "0.9.0")]);

            var md = DiffFormatter.Format(diff, "markdown");
            var text = DiffFormatter.Format(diff, "text");

            Assert.Contains("hits: 1234567,", md, StringComparison.Ordinal);
            Assert.DoesNotContain("1.234.567", md, StringComparison.Ordinal);
            Assert.DoesNotContain("1.234.567", text, StringComparison.Ordinal);
        }
        finally
        {
            CultureInfo.CurrentCulture = original;
        }
    }

    [Fact]
    public void Output_UsesLfOnly()
    {
        var diff = SampleDiff();

        Assert.DoesNotContain('\r', DiffFormatter.Markdown(diff));
        Assert.DoesNotContain('\r', DiffFormatter.Text(diff));
    }

    [Fact]
    public void Format_NullArguments_Throw()
    {
        var diff = SampleDiff();

        Assert.Throws<ArgumentNullException>(() => DiffFormatter.Format(null!, "markdown"));
        Assert.Throws<ArgumentNullException>(() => DiffFormatter.Format(diff, null!));
    }

    private static LedgerDiffResult SampleDiff() =>
        LedgerDiff.Compare(
            "a",
            [Entry("a", "R#Run", "R.cs:1", "f1", "SELECT f1")],
            "b",
            [Entry("b", "R#Run", "R.cs:1", "f2", "SELECT f2"), Entry("b", "N#New", "N.cs:1", "f3", "SELECT f3")]);

    private static LedgerEntry Entry(
        string build,
        string siteKey,
        string location,
        string fingerprint,
        string sql,
        long hitCount = 1,
        string? firstSeen = null) =>
        new(build, siteKey, location, fingerprint, sql, hitCount, firstSeen ?? build);
}
