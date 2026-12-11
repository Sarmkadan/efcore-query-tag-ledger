namespace EfCoreQueryTagLedger.Tests;

public class SqlNormalizerUnarySignTests
{
    [Fact]
    public void NegativeLiteral_AfterComparison_FoldsToPlaceholder()
    {
        var negative = SqlNormalizer.Normalize("SELECT 1 FROM t WHERE a > -1");
        Assert.Equal(SqlNormalizer.Normalize("SELECT 1 FROM t WHERE a > 1"), negative);
        Assert.Equal("SELECT ? FROM T WHERE A > ?", negative);
    }

    [Fact]
    public void PositiveSignedLiteral_Folds()
    {
        Assert.Equal(SqlNormalizer.Normalize("SELECT a FROM t WHERE a = 5"), SqlNormalizer.Normalize("SELECT a FROM t WHERE a = +5"));
    }

    [Fact]
    public void BinarySubtraction_IsPreserved()
    {
        Assert.Equal("SELECT A - ? FROM T", SqlNormalizer.Normalize("SELECT a - 1 FROM t"));
    }

    [Fact]
    public void SubtractionAfterParenthesis_IsPreserved()
    {
        Assert.Equal("SELECT (A) - ? FROM T", SqlNormalizer.Normalize("SELECT (a) - 1 FROM t"));
    }

    [Fact]
    public void NegativeLiteralInList_StillFoldsList()
    {
        Assert.Equal("SELECT A FROM T WHERE A IN (?...)", SqlNormalizer.Normalize("SELECT a FROM t WHERE a IN (-1, -2, 3)"));
    }

    [Fact]
    public void DoubleMinus_IsStillAComment()
    {
        Assert.Equal("SELECT ?", SqlNormalizer.Normalize("SELECT 1 --2"));
    }

    [Fact]
    public void NegativeAfterComma()
    {
        Assert.Equal("SELECT A FROM T LIMIT ? OFFSET ?", SqlNormalizer.Normalize("SELECT a FROM t LIMIT 5 OFFSET -1"));
        Assert.Equal("SELECT COALESCE (A, ?) FROM T", SqlNormalizer.Normalize("SELECT COALESCE(a, -1) FROM t"));
    }
}
