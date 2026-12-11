using System.Reflection;

namespace EfCoreQueryTagLedger.Tests;

// Each case is NormalizerCorpus/<name>.sql with its normalized form in <name>.expected. An optional <name>.alt.sql
// holds the same query with different literal values and parameter names and must normalize to the same expected text.
public class NormalizerCorpusTests
{
    private const string ResourceFolder = "NormalizerCorpus.";
    private const string Marker = "LEAK";
    private static readonly Assembly TestAssembly = typeof(NormalizerCorpusTests).Assembly;

    public static IEnumerable<object[]> Cases() => CaseNames(".expected").Select(name => new object[] { name });

    public static IEnumerable<object[]> AltCases() => CaseNames(".alt.sql").Select(name => new object[] { name });

    [Fact]
    public void Corpus_IsDiscovered()
    {
        Assert.NotEmpty(CaseNames(".expected"));
    }

    [Theory]
    [MemberData(nameof(Cases))]
    public void Corpus_NormalizesToExpectedShape(string name)
    {
        Assert.Equal(ReadExpected(name), SqlNormalizer.Normalize(Read(name + ".sql")));
    }

    [Theory]
    [MemberData(nameof(AltCases))]
    public void Corpus_DifferentLiterals_NormalizeIdentically(string name)
    {
        Assert.Equal(ReadExpected(name), SqlNormalizer.Normalize(Read(name + ".alt.sql")));
    }

    [Theory]
    [MemberData(nameof(Cases))]
    public void Corpus_LiteralAndCommentText_DoesNotLeak(string name)
    {
        var sql = Read(name + ".sql");
        Assert.Contains(Marker, sql, StringComparison.Ordinal);
        Assert.DoesNotContain(Marker, SqlNormalizer.Normalize(sql), StringComparison.OrdinalIgnoreCase);
    }

    private static IEnumerable<string> CaseNames(string suffix) =>
        TestAssembly.GetManifestResourceNames()
            .Where(n => n.Contains(ResourceFolder, StringComparison.Ordinal) && n.EndsWith(suffix, StringComparison.Ordinal))
            .Select(n => n[(n.IndexOf(ResourceFolder, StringComparison.Ordinal) + ResourceFolder.Length)..^suffix.Length])
            .OrderBy(n => n, StringComparer.Ordinal);

    private static string ReadExpected(string name) => Read(name + ".expected").TrimEnd('\r', '\n');

    private static string Read(string fileName)
    {
        var resource = TestAssembly.GetManifestResourceNames()
            .Single(n => n.EndsWith(ResourceFolder + fileName, StringComparison.Ordinal));
        using var stream = TestAssembly.GetManifestResourceStream(resource)
            ?? throw new InvalidOperationException($"Missing embedded resource '{resource}'.");
        using var reader = new StreamReader(stream);
        return reader.ReadToEnd();
    }
}
