using System.Globalization;
using System.Runtime.CompilerServices;
using Microsoft.EntityFrameworkCore;

namespace EfCoreQueryTagLedger;

/// <summary>
/// Extension methods that capture the call site of a LINQ query at compile time.
/// </summary>
public static class QueryableCallSiteExtensions
{
    /// <summary>
    /// The prefix of the tag line that carries the captured call site.
    /// </summary>
    public const string TagPrefix = "ledger-site: ";

    /// <summary>
    /// Tags the query with the caller's file, line and member so the ledger can attribute the generated SQL.
    /// </summary>
    public static IQueryable<T> TagCallSite<T>(
        this IQueryable<T> source,
        [CallerFilePath] string filePath = "",
        [CallerLineNumber] int lineNumber = 0,
        [CallerMemberName] string memberName = "")
    {
        ArgumentNullException.ThrowIfNull(source);
        return source.TagWith(FormatTag(filePath, lineNumber, memberName));
    }

    internal static string FormatTag(string filePath, int lineNumber, string memberName)
    {
        var file = filePath.Replace('\n', ' ').Replace('\r', ' ');
        var member = string.IsNullOrEmpty(memberName) ? "?" : memberName.Replace('\n', ' ').Replace('\r', ' ');
        return string.Create(CultureInfo.InvariantCulture, $"{TagPrefix}{file}|{lineNumber}|{member}");
    }
}
