namespace EfCoreQueryTagLedger.Cli;

/// <summary>
/// Parsed command-line arguments.
/// </summary>
internal sealed class CliArguments
{
    public string Command { get; private init; } = string.Empty;

    public string Store { get; private set; } = "query-ledger.db";

    public string? From { get; private set; }

    public string? To { get; private set; }

    public string Format { get; private set; } = "markdown";

    public string? Output { get; private set; }

    public bool FailOnChange { get; private set; }

    public string? Build { get; private set; }

    public static CliArguments Parse(IReadOnlyList<string> args)
    {
        if (args.Count == 0 || args[0].StartsWith('-'))
        {
            throw new CliException("Missing command. Use one of: diff, builds, show.");
        }

        var result = new CliArguments { Command = args[0].ToLowerInvariant() };
        for (var i = 1; i < args.Count; i++)
        {
            var name = args[i];
            switch (name)
            {
                case "--store" or "--db":
                    result.Store = Value(args, ref i);
                    break;
                case "--from":
                    result.From = Value(args, ref i);
                    break;
                case "--to":
                    result.To = Value(args, ref i);
                    break;
                case "--format":
                    result.Format = Value(args, ref i);
                    break;
                case "--output" or "-o":
                    result.Output = Value(args, ref i);
                    break;
                case "--build":
                    result.Build = Value(args, ref i);
                    break;
                case "--fail-on-change":
                    result.FailOnChange = true;
                    break;
                default:
                    throw new CliException($"Unknown option '{name}'.");
            }
        }

        return result;
    }

    private static string Value(IReadOnlyList<string> args, ref int i)
    {
        if (i + 1 >= args.Count || args[i + 1].StartsWith("--", StringComparison.Ordinal))
        {
            throw new CliException($"Option '{args[i]}' requires a value.");
        }

        i++;
        return args[i];
    }
}

/// <summary>
/// A user-facing command-line error.
/// </summary>
internal sealed class CliException(string message) : Exception(message);
