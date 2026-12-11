namespace EfCoreQueryTagLedger.Tests;

public class SqlNormalizerTests
{
    [Fact]
    public void Normalize_StringAndNumberLiterals_BecomePlaceholders()
    {
        var sql = "SELECT * FROM \"Blogs\" WHERE \"Name\" = 'it''s' AND \"Rating\" > 3.5";
        Assert.Equal("SELECT * FROM \"Blogs\" WHERE \"Name\" = ? AND \"Rating\" > ?", SqlNormalizer.Normalize(sql));
    }

    [Theory]
    [InlineData("SELECT a FROM t WHERE id = @p0")]
    [InlineData("SELECT a FROM t WHERE id = @__id_0")]
    [InlineData("SELECT a FROM t WHERE id = :id")]
    [InlineData("SELECT a FROM t WHERE id = $1")]
    [InlineData("SELECT a FROM t WHERE id = ?")]
    [InlineData("select   a\n from t\twhere id = 42")]
    public void Normalize_ParameterStyles_ProduceSameShape(string sql)
    {
        Assert.Equal("SELECT A FROM T WHERE ID = ?", SqlNormalizer.Normalize(sql));
    }

    [Fact]
    public void Normalize_InLists_AreFoldedRegardlessOfLength()
    {
        var a = SqlNormalizer.Normalize("SELECT a FROM t WHERE id IN (1, 2, 3)");
        var b = SqlNormalizer.Normalize("SELECT a FROM t WHERE id IN (@p0,@p1)");
        var c = SqlNormalizer.Normalize("SELECT a FROM t WHERE id IN ('x', -4, NULL)");
        Assert.Equal("SELECT A FROM T WHERE ID IN (?...)", a);
        Assert.Equal(a, b);
        Assert.Equal(a, c);
    }

    [Fact]
    public void Normalize_InSubquery_IsNotFolded()
    {
        var sql = SqlNormalizer.Normalize("SELECT a FROM t WHERE id IN (SELECT id FROM u)");
        Assert.Equal("SELECT A FROM T WHERE ID IN (SELECT ID FROM U)", sql);
    }

    [Fact]
    public void Normalize_Comments_AreRemoved()
    {
        var sql = "-- ledger-site: a.cs|1|M\n-- query-ledger: fp=x\n/* block */SELECT 1 -- trailing";
        Assert.Equal("SELECT ?", SqlNormalizer.Normalize(sql));
    }

    [Fact]
    public void Normalize_QuotedIdentifiers_KeepCaseAndDigits()
    {
        var sql = SqlNormalizer.Normalize("SELECT \"b\".\"Col1\", [Other2], `x3` FROM \"Blogs\" AS \"b\"");
        Assert.Equal("SELECT \"b\".\"Col1\", [Other2], `x3` FROM \"Blogs\" AS \"b\"", sql);
    }

    [Fact]
    public void Normalize_AliasesWithDigits_AreNotTreatedAsNumbers()
    {
        Assert.Equal("SELECT T0.ID FROM T AS T0", SqlNormalizer.Normalize("SELECT t0.id FROM t AS t0"));
    }

    [Fact]
    public void Normalize_PrefixedStringsHexAndExponent_AreLiterals()
    {
        var sql = SqlNormalizer.Normalize("SELECT N'abc', X'0F', 0xFF, 1.5e-3 FROM t");
        Assert.Equal("SELECT ?, ?, ?, ? FROM T", sql);
    }

    [Fact]
    public void Normalize_TrailingSemicolonAndCasts_AreStable()
    {
        Assert.Equal("SELECT ?::TEXT FROM T", SqlNormalizer.Normalize("SELECT $1::text FROM t;"));
    }

    [Fact]
    public void Normalize_SystemVariables_AreKept()
    {
        Assert.Equal("SELECT @@ROWCOUNT", SqlNormalizer.Normalize("SELECT @@rowcount"));
    }

    [Fact]
    public void Normalize_UnterminatedLiteral_DoesNotThrow()
    {
        Assert.Equal("SELECT ?", SqlNormalizer.Normalize("SELECT 'oops"));
    }

    [Fact]
    public void Normalize_SingleValueEquality_IsKeptByDefault()
    {
        const string sql = "SELECT \"b\".\"Id\" FROM \"Blogs\" AS \"b\" WHERE \"b\".\"Id\" = @p0";
        var expected = "SELECT \"b\".\"Id\" FROM \"Blogs\" AS \"b\" WHERE \"b\".\"Id\" = ?";
        Assert.Equal(expected, SqlNormalizer.Normalize(sql));
        Assert.Equal(expected, SqlNormalizer.Normalize(sql, new SqlNormalizerSettings()));
    }

    [Fact]
    public void Normalize_FoldSingleValueEquality_MatchesInListOfAnySize()
    {
        var settings = new SqlNormalizerSettings { FoldSingleValueEquality = true };
        const string prefix = "SELECT \"b\".\"Id\" FROM \"Blogs\" AS \"b\" WHERE ";
        var one = SqlNormalizer.Normalize(prefix + "\"b\".\"Id\" = @p0", settings);
        var list = SqlNormalizer.Normalize(prefix + "\"b\".\"Id\" IN (@p0, @p1, @p2, @p3, @p4)", settings);

        Assert.Equal("SELECT \"b\".\"Id\" FROM \"Blogs\" AS \"b\" WHERE \"b\".\"Id\" IN (?...)", one);
        Assert.Equal(list, one);
    }

    [Fact]
    public void Normalize_FoldSingleValueEquality_OnlyFoldsPredicates()
    {
        var settings = new SqlNormalizerSettings { FoldSingleValueEquality = true };

        Assert.Equal(
            "UPDATE \"Blogs\" SET \"Rating\" = ? WHERE \"Id\" IN (?...)",
            SqlNormalizer.Normalize("UPDATE \"Blogs\" SET \"Rating\" = @p0 WHERE \"Id\" = @p1", settings));
        Assert.Equal(
            "SELECT A FROM T WHERE LOWER (NAME) = ?",
            SqlNormalizer.Normalize("SELECT a FROM t WHERE lower(name) = @p0", settings));
        Assert.Equal(
            "SELECT A FROM T WHERE ID = ? + ?",
            SqlNormalizer.Normalize("SELECT a FROM t WHERE id = @p0 + 1", settings));
    }

    [Fact]
    public void Normalize_BracketIdentifierWithEscapedBracket_IsOneToken()
    {
        Assert.Equal("SELECT [a]]b] FROM [dbo].[T]", SqlNormalizer.Normalize("SELECT [a]]b] FROM [dbo].[T]"));
    }

    [Fact]
    public void Normalize_ArrayConstructor_LiteralsAreStripped()
    {
        var a = SqlNormalizer.Normalize("SELECT ARRAY[1,2,3]");
        var b = SqlNormalizer.Normalize("SELECT ARRAY[4,5,6]");
        Assert.Equal(a, b);
        Assert.DoesNotContain(a, c => char.IsDigit(c));

        var secret = SqlNormalizer.Normalize("SELECT ARRAY['secret']");
        Assert.DoesNotContain("secret", secret);
    }

    [Fact]
    public void Normalize_ArraySubscript_IsPlaceholder()
    {
        var a = SqlNormalizer.Normalize("SELECT tags[1] FROM t");
        Assert.Equal(SqlNormalizer.Normalize("SELECT tags[2] FROM t"), a);
        Assert.DoesNotContain(a, c => char.IsDigit(c));
    }

    [Fact]
    public void Normalize_BracketAfterWhitespace_StaysIdentifier()
    {
        Assert.Equal(
            "SELECT X FROM [Order Details] AS [o]",
            SqlNormalizer.Normalize("SELECT x FROM [Order Details] AS [o]"));
    }

    [Fact]
    public void Normalize_UnterminatedBracket_DoesNotThrow()
    {
        Assert.Equal("SELECT [oops", SqlNormalizer.Normalize("SELECT [oops"));
    }
}
