namespace EfCoreQueryTagLedger.Tests;

public class QueryFingerprintTests
{
    [Fact]
    public void Compute_IsSha256PrefixOfNormalizedSql()
    {
        Assert.Equal("cbdad22696347a46", QueryFingerprint.Compute("SELECT ? FROM \"T\""));
    }

    [Fact]
    public void FromSql_IgnoresLiteralsAndWhitespace()
    {
        var a = QueryFingerprint.FromSql("SELECT * FROM t WHERE id = 1");
        var b = QueryFingerprint.FromSql("select *\n  from t where id = @p0");
        Assert.Equal(a, b);
        Assert.Equal(16, a.Length);
    }

    [Fact]
    public void FromSql_DifferentShapes_DifferentFingerprints()
    {
        Assert.NotEqual(
            QueryFingerprint.FromSql("SELECT a FROM t WHERE id = 1"),
            QueryFingerprint.FromSql("SELECT a FROM t WHERE id > 1"));
    }
}
