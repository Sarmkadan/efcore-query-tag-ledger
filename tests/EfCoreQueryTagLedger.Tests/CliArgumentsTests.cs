using EfCoreQueryTagLedger.Cli;

namespace EfCoreQueryTagLedger.Tests;

public sealed class CliArgumentsTests
{
    [Fact]
    public void Parse_Defaults()
    {
        var parsed = CliArguments.Parse(["diff"]);

        Assert.Equal("diff", parsed.Command);
        Assert.Equal("query-ledger.db", parsed.Store);
        Assert.Equal("markdown", parsed.Format);
        Assert.Null(parsed.From);
        Assert.Null(parsed.To);
        Assert.Null(parsed.Output);
        Assert.Null(parsed.Build);
        Assert.False(parsed.FailOnChange);
    }

    [Fact]
    public void Parse_CommandIsLowerCased()
    {
        Assert.Equal("diff", CliArguments.Parse(["DIFF"]).Command);
    }

    [Fact]
    public void Parse_Aliases_DbAndShortOutput()
    {
        var parsed = CliArguments.Parse(["diff", "--db", "a.db", "-o", "out.md"]);

        Assert.Equal("a.db", parsed.Store);
        Assert.Equal("out.md", parsed.Output);
    }

    [Fact]
    public void Parse_RepeatedOption_LastWins()
    {
        var parsed = CliArguments.Parse(["diff", "--from", "a", "--from", "b", "--format", "text", "--format", "markdown"]);

        Assert.Equal("b", parsed.From);
        Assert.Equal("markdown", parsed.Format);
    }

    [Fact]
    public void Parse_MissingValueAtEnd_Throws()
    {
        var ex = Assert.Throws<CliException>(() => CliArguments.Parse(["diff", "--from"]));
        Assert.Equal("Option '--from' requires a value.", ex.Message);
    }

    [Fact]
    public void Parse_ValueLooksLikeOption_Throws()
    {
        var ex = Assert.Throws<CliException>(() => CliArguments.Parse(["diff", "--from", "--to", "b"]));
        Assert.Equal("Option '--from' requires a value.", ex.Message);
    }

    [Fact]
    public void Parse_SingleDashValue_IsAccepted()
    {
        var parsed = CliArguments.Parse(["diff", "--from", "-rc1"]);

        Assert.Equal("-rc1", parsed.From);
    }

    [Fact]
    public void Parse_NoArguments_Throws()
    {
        var ex = Assert.Throws<CliException>(() => CliArguments.Parse([]));
        Assert.StartsWith("Missing command.", ex.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Parse_OptionBeforeCommand_Throws()
    {
        var ex = Assert.Throws<CliException>(() => CliArguments.Parse(["--store", "x.db", "diff"]));
        Assert.StartsWith("Missing command.", ex.Message, StringComparison.Ordinal);
    }
}
