using System.Globalization;
using EfCoreQueryTagLedger.Cli;
using Microsoft.Data.Sqlite;

namespace EfCoreQueryTagLedger.Tests;

[CollectionDefinition("Culture", DisableParallelization = true)]
public sealed class CultureCollectionDefinition;

[Collection("Culture")]
public sealed class CultureInvarianceTests
{
    private static readonly string[] _cultures = ["tr-TR", "ar-SA", "de-DE", "fa-IR"];

    [Fact]
    public void Normalize_TitleAndIndexWords_SameAsInvariant()
    {
        const string sql = "select title, id from items where isbn = 'x'";
        var expected = InvariantValue(() => SqlNormalizer.Normalize(sql));
        Assert.Contains("TITLE", expected, StringComparison.Ordinal);

        ForEachCulture(() =>
        {
            var actual = SqlNormalizer.Normalize(sql);
            Assert.Equal(expected, actual);
            Assert.Contains("TITLE", actual, StringComparison.Ordinal);
            Assert.Contains("ID", actual, StringComparison.Ordinal);
            Assert.Contains("ITEMS", actual, StringComparison.Ordinal);
            Assert.Contains("ISBN", actual, StringComparison.Ordinal);
            Assert.DoesNotContain("İ", actual, StringComparison.Ordinal);
        });
    }

    [Fact]
    public void Fingerprint_SameUnderAllCultures()
    {
        const string sql = "SELECT id, title FROM items WHERE isbn = 'x' AND year > 1999 ORDER BY title";
        var expected = InvariantValue(() => QueryFingerprint.FromSql(sql));
        Assert.Matches("^[0-9a-f]{16}$", expected);

        ForEachCulture(() => Assert.Equal(expected, QueryFingerprint.FromSql(sql)));
    }

    [Fact]
    public void FormatTag_LineNumbers_AreAsciiDigits()
    {
        ForEachCulture(() =>
            Assert.Equal("ledger-site: a.cs|1234567|M", QueryableCallSiteExtensions.FormatTag("a.cs", 1234567, "M")));
    }

    [Fact]
    public void DiffFormatter_Markdown_HitCountsAreAscii()
    {
        var changes = Enumerable.Range(0, 12)
            .Select(i => new ShapeChange(
                ShapeChangeKind.Added,
                $"site{i}",
                $"S{i}.cs:1",
                [],
                [new LedgerEntry("b", $"site{i}", $"S{i}.cs:1", $"f{i}", "SELECT ?", 1234567, "b")]))
            .ToList();
        var diff = new LedgerDiffResult("a", "b", changes, 0);

        ForEachCulture(() =>
        {
            var md = DiffFormatter.Markdown(diff);
            Assert.Contains("hits: 1234567", md, StringComparison.Ordinal);
            Assert.Contains("| 12 |", md, StringComparison.Ordinal);
            Assert.DoesNotContain("1,234,567", md, StringComparison.Ordinal);
            Assert.DoesNotContain("1.234.567", md, StringComparison.Ordinal);
            Assert.False(md.Any(ch => ch > 127 && char.IsDigit(ch)), md);
        });
    }

    [Fact]
    public void Cli_Command_IsCaseInsensitiveUnderTurkishCulture()
    {
        ForEachCulture(() =>
        {
            Assert.Equal("diff", CliArguments.Parse(["DIFF", "--from", "1", "--to", "2"]).Command);
            Assert.Equal("show", CliArguments.Parse(["SHOW", "--build", "1"]).Command);
            Assert.Equal("builds", CliArguments.Parse(["Builds"]).Command);

            using var stdout = new StringWriter();
            using var stderr = new StringWriter();
            var code = CliRunner.Run(["INFO"], stdout, stderr);
            Assert.Equal(CliRunner.UsageError, code);
            Assert.Contains("INFO", stderr.ToString(), StringComparison.Ordinal);
        });
    }

    [Fact]
    public void FormatName_CaseInsensitive_Turkish()
    {
        var diff = new LedgerDiffResult("a", "b", [], 3);

        ForEachCulture(() =>
        {
            Assert.Equal(DiffFormatter.Markdown(diff), DiffFormatter.Format(diff, "MARKDOWN"));
            Assert.Equal(DiffFormatter.Text(diff), DiffFormatter.Format(diff, "TEXT"));
        });
    }

    [Fact]
    public void Ledger_CreatedUtc_IsIso8601Invariant()
    {
        ForEachCulture(() =>
        {
            using var db = new TestDb();
            db.Ledger.Record("1.0", null, "fp1", "SELECT ?");
            db.Ledger.Flush();

            using var connection = new SqliteConnection($"Data Source={db.LedgerPath};Mode=ReadOnly");
            connection.Open();
            using var command = connection.CreateCommand();
            command.CommandText = "SELECT created_utc FROM builds WHERE label = $label";
            command.Parameters.AddWithValue("$label", "1.0");
            var created = Assert.IsType<string>(command.ExecuteScalar());

            Assert.Matches(@"^[0-9]{4}-[0-9]{2}-[0-9]{2}T[0-9]{2}:[0-9]{2}:[0-9]{2}\.[0-9]+Z$", created);
        });
    }

    [Fact]
    public void Normalize_ArabicIndicDigits_AreTreatedAsNumbers()
    {
        const string sql = "SELECT * FROM t WHERE a = ٣";
        var expected = InvariantValue(() => SqlNormalizer.Normalize(sql));
        Assert.Contains("WHERE A = ?", expected, StringComparison.Ordinal);

        ForEachCulture(() => Assert.Equal(expected, SqlNormalizer.Normalize(sql)));
    }

    private static T InvariantValue<T>(Func<T> body)
    {
        var originalCulture = CultureInfo.CurrentCulture;
        var originalUiCulture = CultureInfo.CurrentUICulture;
        try
        {
            CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
            CultureInfo.CurrentUICulture = CultureInfo.InvariantCulture;
            return body();
        }
        finally
        {
            CultureInfo.CurrentCulture = originalCulture;
            CultureInfo.CurrentUICulture = originalUiCulture;
        }
    }

    private static void ForEachCulture(Action body)
    {
        foreach (var name in _cultures)
        {
            WithCulture(name, body);
        }
    }

    private static void WithCulture(string name, Action body)
    {
        CultureInfo culture;
        try
        {
            culture = CultureInfo.GetCultureInfo(name);
        }
        catch (CultureNotFoundException)
        {
            return;
        }

        // In invariant-globalization mode every culture collapses to the invariant one, so there is nothing to test.
        if (CultureInfo.GetCultureInfo("tr-TR").Name != "tr-TR")
        {
            return;
        }

        var originalCulture = CultureInfo.CurrentCulture;
        var originalUiCulture = CultureInfo.CurrentUICulture;
        try
        {
            CultureInfo.CurrentCulture = culture;
            CultureInfo.CurrentUICulture = culture;
            body();
        }
        finally
        {
            CultureInfo.CurrentCulture = originalCulture;
            CultureInfo.CurrentUICulture = originalUiCulture;
        }
    }
}
