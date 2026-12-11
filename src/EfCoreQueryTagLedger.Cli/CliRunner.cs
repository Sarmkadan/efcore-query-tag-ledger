using System.Globalization;
using Microsoft.Data.Sqlite;

namespace EfCoreQueryTagLedger.Cli;

/// <summary>
/// Executes <c>query-ledger</c> commands.
/// </summary>
internal static class CliRunner
{
    public const int Success = 0;
    public const int ChangesFound = 1;
    public const int UsageError = 2;
    public const int LedgerError = 3;

    private const string _usage = """
        Usage:
          query-ledger diff --from <build> --to <build> [--store ledger.db] [--format markdown|text] [--output file] [--fail-on-change]
          query-ledger builds [--store ledger.db]
          query-ledger show --build <build> [--store ledger.db]
          query-ledger help | --help | -h
        Options also accept the --name=value form.
        """;

    public static int Run(string[] args, TextWriter stdout, TextWriter stderr)
    {
        try
        {
            var parsed = CliArguments.Parse(args);
            return parsed.Command switch
            {
                "diff" => Diff(parsed, stdout),
                "builds" => Builds(parsed, stdout),
                "show" => Show(parsed, stdout),
                "help" or "--help" => Help(stdout),
                _ => throw new CliException($"Unknown command '{parsed.Command}'."),
            };
        }
        catch (Exception ex) when (ex is CliException or ArgumentException)
        {
            stderr.WriteLine("error: " + ex.Message);
            stderr.WriteLine(_usage);
            return UsageError;
        }
        catch (Exception ex) when (ex is InvalidDataException or SqliteException or IOException or UnauthorizedAccessException)
        {
            stderr.WriteLine("error: " + ex.Message);
            return LedgerError;
        }
    }

    private static int Help(TextWriter stdout)
    {
        stdout.WriteLine(_usage);
        return Success;
    }

    private static QueryLedger OpenExisting(CliArguments args)
    {
        if (!File.Exists(args.Store))
        {
            throw new CliException($"Ledger file '{args.Store}' does not exist.");
        }

        return QueryLedger.OpenReadOnly(args.Store);
    }

    private static int Diff(CliArguments args, TextWriter stdout)
    {
        if (args.From is null || args.To is null)
        {
            throw new CliException("diff requires --from and --to.");
        }

        var ledger = OpenExisting(args);
        EnsureBuildExists(ledger, args.From);
        EnsureBuildExists(ledger, args.To);
        var diff = LedgerDiff.Compare(ledger, args.From, args.To);
        var text = DiffFormatter.Format(diff, args.Format);
        if (args.Output is not null)
        {
            var dir = Path.GetDirectoryName(Path.GetFullPath(args.Output));
            if (!string.IsNullOrEmpty(dir))
            {
                Directory.CreateDirectory(dir);
            }

            File.WriteAllText(args.Output, text);
            stdout.WriteLine(string.Create(CultureInfo.InvariantCulture, $"Wrote {diff.Changes.Count} change(s) to {args.Output}"));
        }
        else
        {
            stdout.Write(text);
        }

        return args.FailOnChange && diff.HasChanges ? ChangesFound : Success;
    }

    private static int Builds(CliArguments args, TextWriter stdout)
    {
        var ledger = OpenExisting(args);
        foreach (var build in ledger.GetBuilds())
        {
            stdout.WriteLine(string.Create(CultureInfo.InvariantCulture, $"{build}\t{ledger.GetEntries(build).Count} shapes"));
        }

        return Success;
    }

    private static int Show(CliArguments args, TextWriter stdout)
    {
        if (args.Build is null)
        {
            throw new CliException("show requires --build.");
        }

        var ledger = OpenExisting(args);
        EnsureBuildExists(ledger, args.Build);
        foreach (var e in ledger.GetEntries(args.Build))
        {
            stdout.WriteLine(string.Create(CultureInfo.InvariantCulture, $"{e.Fingerprint}\t{e.HitCount}\t{e.Location}\t{e.NormalizedSql}"));
        }

        return Success;
    }

    private static void EnsureBuildExists(QueryLedger ledger, string build)
    {
        var builds = ledger.GetBuilds();
        if (builds.Contains(build, StringComparer.Ordinal))
        {
            return;
        }

        if (builds.Count == 0)
        {
            throw new CliException($"Build '{build}' not found in {ledger.FilePath}. The ledger has no builds yet.");
        }

        var shown = builds.TakeLast(10).ToList();
        var hidden = builds.Count - shown.Count;
        var known = string.Join(", ", shown) + (hidden > 0 ? $" (and {hidden} more)" : string.Empty);
        var candidates = builds
            .Where(b => string.Equals(b.Trim(), build.Trim(), StringComparison.OrdinalIgnoreCase))
            .ToList();
        var hint = candidates.Count == 1 ? $" Did you mean '{candidates[0]}'?" : string.Empty;
        throw new CliException($"Build '{build}' not found in {ledger.FilePath}. Known builds: {known}.{hint}");
    }
}
