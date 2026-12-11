using System.Data.Common;
using System.Runtime.CompilerServices;
using Microsoft.EntityFrameworkCore.Diagnostics;

namespace EfCoreQueryTagLedger;

/// <summary>
/// Prepends a comment with the call site and SQL fingerprint to every command and records the shape in the ledger.
/// </summary>
public sealed class CallSiteTagInterceptor : DbCommandInterceptor
{
    /// <summary>The prefix of the comment line written into executed SQL.</summary>
    public const string CommentPrefix = "-- query-ledger: ";

    private readonly QueryLedgerOptions _options;
    private readonly QueryLedger _ledger;
    private readonly CallSiteResolver _resolver;
    private readonly SqlNormalizerSettings _normalizerSettings;

    // Command objects this interceptor has already counted. Retries re-run the same DbCommand, and with
    // Comment(false) the text carries no marker to detect them by, so the object itself is the key.
    private readonly ConditionalWeakTable<DbCommand, object> _countedCommands = new();
    private static readonly object CountedMarker = new();

    /// <summary>
    /// Initializes a new instance of the <see cref="CallSiteTagInterceptor"/> class.
    /// </summary>
    public CallSiteTagInterceptor(QueryLedgerOptions options, QueryLedger ledger)
    {
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(ledger);
        _options = options;
        _ledger = ledger;
        _resolver = new CallSiteResolver(options);
        _normalizerSettings = new SqlNormalizerSettings { FoldSingleValueEquality = options.FoldSingleValueEqualityEnabled };
    }

    /// <inheritdoc />
    public override InterceptionResult<DbDataReader> ReaderExecuting(DbCommand command, CommandEventData eventData, InterceptionResult<DbDataReader> result)
    {
        Process(command);
        return result;
    }

    /// <inheritdoc />
    public override ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(DbCommand command, CommandEventData eventData, InterceptionResult<DbDataReader> result, CancellationToken cancellationToken = default)
    {
        Process(command);
        return ValueTask.FromResult(result);
    }

    /// <inheritdoc />
    public override InterceptionResult<object> ScalarExecuting(DbCommand command, CommandEventData eventData, InterceptionResult<object> result)
    {
        Process(command);
        return result;
    }

    /// <inheritdoc />
    public override ValueTask<InterceptionResult<object>> ScalarExecutingAsync(DbCommand command, CommandEventData eventData, InterceptionResult<object> result, CancellationToken cancellationToken = default)
    {
        Process(command);
        return ValueTask.FromResult(result);
    }

    /// <inheritdoc />
    public override InterceptionResult<int> NonQueryExecuting(DbCommand command, CommandEventData eventData, InterceptionResult<int> result)
    {
        Process(command);
        return result;
    }

    /// <inheritdoc />
    public override ValueTask<InterceptionResult<int>> NonQueryExecutingAsync(DbCommand command, CommandEventData eventData, InterceptionResult<int> result, CancellationToken cancellationToken = default)
    {
        Process(command);
        return ValueTask.FromResult(result);
    }

    /// <summary>
    /// Builds the comment line for a call site and fingerprint.
    /// </summary>
    public static string BuildComment(CallSite? site, string fingerprint) =>
        site is null
            ? $"{CommentPrefix}fp={fingerprint}"
            : $"{CommentPrefix}fp={fingerprint} site={site.Location} member={site.Member}";

    /// <summary>
    /// Returns <see langword="true"/> when the leading comment lines of <paramref name="text"/> already contain a
    /// ledger line, regardless of which interceptor wrote the lines above it.
    /// </summary>
    internal static bool HasLedgerHeader(string text)
    {
        using var reader = new StringReader(text);
        for (var line = reader.ReadLine(); line is not null; line = reader.ReadLine())
        {
            if (line.StartsWith(CommentPrefix, StringComparison.Ordinal))
            {
                return true;
            }

            if (!line.StartsWith("--", StringComparison.Ordinal))
            {
                return false;
            }
        }

        return false;
    }

    // A command is counted once per DbCommand object: a retry re-runs the same object, so it is not a new hit.
    // Commands that already carry a ledger line in their comment header (for example after a retry, or when another
    // interceptor prepended its own comment and this one runs again) are skipped without being counted or re-tagged.
    internal void Process(DbCommand command)
    {
        var text = command.CommandText;
        if (string.IsNullOrWhiteSpace(text) || HasLedgerHeader(text))
        {
            return;
        }

        if (!_countedCommands.TryAdd(command, CountedMarker))
        {
            return;
        }

        // A stored procedure's CommandText is only the procedure name; the tokenizer would read it as SQL.
        var normalized = command.CommandType == System.Data.CommandType.StoredProcedure
            ? "EXEC " + text.Trim().ToUpperInvariant()
            : SqlNormalizer.Normalize(text, _normalizerSettings);
        var fingerprint = QueryFingerprint.Compute(normalized);
        var site = _resolver.Resolve(text);
        _ledger.Record(_options.BuildLabel, site, fingerprint, normalized);

        // Only Text commands take a leading comment: a comment before a procedure or table name makes the server
        // reject the command.
        if (_options.CommentEnabled && command.CommandType == System.Data.CommandType.Text)
        {
            command.CommandText = BuildComment(site, fingerprint) + "\n" + text;
        }
    }
}
