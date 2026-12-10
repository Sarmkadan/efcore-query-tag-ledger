using System.Data.Common;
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

    internal void Process(DbCommand command)
    {
        var text = command.CommandText;
        if (string.IsNullOrWhiteSpace(text) || text.StartsWith(CommentPrefix, StringComparison.Ordinal))
        {
            return;
        }

        var normalized = SqlNormalizer.Normalize(text, _normalizerSettings);
        var fingerprint = QueryFingerprint.Compute(normalized);
        var site = _resolver.Resolve(text);
        _ledger.Record(_options.BuildLabel, site, fingerprint, normalized);

        if (_options.CommentEnabled)
        {
            command.CommandText = BuildComment(site, fingerprint) + "\n" + text;
        }
    }
}
