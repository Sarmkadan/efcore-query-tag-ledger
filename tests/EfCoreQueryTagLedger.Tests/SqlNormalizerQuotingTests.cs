namespace EfCoreQueryTagLedger.Tests;

public class SqlNormalizerQuotingTests
{
    [Fact]
    public void DollarQuotedString_IsPlaceholder()
    {
        Assert.Equal("SELECT ? FROM T", SqlNormalizer.Normalize("SELECT $$it's secret$$ FROM t"));
    }

    [Fact]
    public void TaggedDollarQuote_IsPlaceholder()
    {
        Assert.Equal("SELECT ?", SqlNormalizer.Normalize("SELECT $body$a$$b$body$"));
    }

    [Fact]
    public void UnterminatedDollarQuote_SwallowsRest_NoException()
    {
        Assert.Equal("SELECT ?", SqlNormalizer.Normalize("SELECT $$it's secret FROM t"));
    }

    [Fact]
    public void EscapeString_BackslashQuote_DoesNotLeak()
    {
        Assert.Equal("SELECT ? FROM T", SqlNormalizer.Normalize("SELECT E'it\\'s secret' FROM t"));
    }

    [Fact]
    public void PlainString_BackslashIsLiteral()
    {
        Assert.Equal("SELECT ?, X FROM T", SqlNormalizer.Normalize("SELECT 'C:\\' , x FROM t"));
    }

    [Fact]
    public void NamedDollarParameter_SameShape()
    {
        var a = SqlNormalizer.Normalize("SELECT a FROM t WHERE a = $id");
        var b = SqlNormalizer.Normalize("SELECT a FROM t WHERE a = $other");
        Assert.Equal("SELECT A FROM T WHERE A = ?", a);
        Assert.Equal(a, b);
    }

    [Fact]
    public void PositionalDollarParameter_Unchanged()
    {
        Assert.Equal("SELECT ?", SqlNormalizer.Normalize("SELECT $1"));
    }

    [Fact]
    public void NestedBlockComment_IsStripped()
    {
        Assert.Equal("SELECT ?", SqlNormalizer.Normalize("/* a /* b */ c */ SELECT 1"));
    }
}
