using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;

namespace EfCoreQueryTagLedger;

/// <summary>
/// Registers the query ledger on a <see cref="DbContextOptionsBuilder"/>.
/// </summary>
public static class DbContextOptionsBuilderExtensions
{
    /// <summary>
    /// Adds the <see cref="CallSiteTagInterceptor"/> backed by a shared <see cref="QueryLedger"/> for the configured store.
    /// </summary>
    public static DbContextOptionsBuilder UseQueryLedger(this DbContextOptionsBuilder optionsBuilder, Action<QueryLedgerOptions> configure)
    {
        ArgumentNullException.ThrowIfNull(optionsBuilder);
        ArgumentNullException.ThrowIfNull(configure);
        ThrowIfAlreadyRegistered(optionsBuilder);
        var options = new QueryLedgerOptions();
        configure(options);
        if (!options.IsEnabled)
        {
            return optionsBuilder;
        }

        return optionsBuilder.AddInterceptors(new CallSiteTagInterceptor(options, QueryLedger.Shared(options.StorePath)));
    }

    /// <summary>
    /// Adds the <see cref="CallSiteTagInterceptor"/> using an explicit ledger instance (useful for tests).
    /// </summary>
    public static DbContextOptionsBuilder UseQueryLedger(this DbContextOptionsBuilder optionsBuilder, QueryLedger ledger, Action<QueryLedgerOptions>? configure = null)
    {
        ArgumentNullException.ThrowIfNull(optionsBuilder);
        ArgumentNullException.ThrowIfNull(ledger);
        ThrowIfAlreadyRegistered(optionsBuilder);
        var options = new QueryLedgerOptions().Store(ledger.FilePath);
        configure?.Invoke(options);
        if (!options.IsEnabled)
        {
            return optionsBuilder;
        }

        return optionsBuilder.AddInterceptors(new CallSiteTagInterceptor(options, ledger));
    }

    private static void ThrowIfAlreadyRegistered(DbContextOptionsBuilder optionsBuilder)
    {
        var interceptors = optionsBuilder.Options.FindExtension<CoreOptionsExtension>()?.Interceptors;
        if (interceptors is not null && interceptors.OfType<CallSiteTagInterceptor>().Any())
        {
            throw new InvalidOperationException("UseQueryLedger was already called on this DbContextOptionsBuilder. Configure the ledger once.");
        }
    }

    /// <summary>
    /// Generic overload of <see cref="UseQueryLedger(DbContextOptionsBuilder, Action{QueryLedgerOptions})"/>.
    /// </summary>
    public static DbContextOptionsBuilder<TContext> UseQueryLedger<TContext>(this DbContextOptionsBuilder<TContext> optionsBuilder, Action<QueryLedgerOptions> configure)
        where TContext : DbContext =>
        (DbContextOptionsBuilder<TContext>)UseQueryLedger((DbContextOptionsBuilder)optionsBuilder, configure);

    /// <summary>
    /// Generic overload of <see cref="UseQueryLedger(DbContextOptionsBuilder, QueryLedger, Action{QueryLedgerOptions})"/>.
    /// </summary>
    public static DbContextOptionsBuilder<TContext> UseQueryLedger<TContext>(this DbContextOptionsBuilder<TContext> optionsBuilder, QueryLedger ledger, Action<QueryLedgerOptions>? configure = null)
        where TContext : DbContext =>
        (DbContextOptionsBuilder<TContext>)UseQueryLedger((DbContextOptionsBuilder)optionsBuilder, ledger, configure);
}
