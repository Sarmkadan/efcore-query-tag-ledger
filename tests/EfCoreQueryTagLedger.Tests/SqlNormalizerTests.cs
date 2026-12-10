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
}
