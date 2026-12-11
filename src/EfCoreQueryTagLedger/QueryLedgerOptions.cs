namespace EfCoreQueryTagLedger;

/// <summary>
/// Fluent configuration for <see cref="DbContextOptionsBuilderExtensions.UseQueryLedger(Microsoft.EntityFrameworkCore.DbContextOptionsBuilder, Action{QueryLedgerOptions})"/>.
/// </summary>
public sealed class QueryLedgerOptions
{
    private readonly List<string> _ignored = [];
    private readonly List<string> _included = [];

    /// <summary>Gets a value indicating whether <c>UseQueryLedger</c> registers the interceptor; when <c>false</c> nothing is created or added.</summary>
    public bool IsEnabled { get; private set; } = true;

    /// <summary>Gets the path of the SQLite ledger database.</summary>
    public string StorePath { get; private set; } = "query-ledger.db";

    /// <summary>Gets the build or release label that observed queries are recorded under.</summary>
    public string BuildLabel { get; private set; } = "dev";

    /// <summary>Gets a value indicating whether a stack walk is used when no call-site tag is present.</summary>
    public bool StackWalkEnabled { get; private set; } = true;

    /// <summary>Gets a value indicating whether the fingerprint comment is written into the executed SQL.</summary>
    public bool CommentEnabled { get; private set; } = true;

    /// <summary>Gets a value indicating whether <c>column = ?</c> predicates are normalized as <c>column IN (?...)</c>.</summary>
    public bool FoldSingleValueEqualityEnabled { get; private set; }

    /// <summary>Gets the optional source root that is stripped from captured file paths.</summary>
    public string? SourceRoot { get; private set; }

    /// <summary>Gets the namespace prefixes skipped during the stack walk.</summary>
    public IReadOnlyList<string> IgnoredNamespaces => _ignored;

    /// <summary>Gets the namespace prefixes that are treated as user code even if they look like framework code.</summary>
    public IReadOnlyList<string> IncludedNamespaces => _included;

    /// <summary>
    /// Enables or disables the ledger. When disabled, <c>UseQueryLedger</c> creates no file or directory and adds no
    /// interceptor, so queries run unchanged. Enabled by default.
    /// </summary>
    public QueryLedgerOptions Enabled(bool enabled)
    {
        IsEnabled = enabled;
        return this;
    }

    /// <summary>Sets the SQLite ledger file.</summary>
    public QueryLedgerOptions Store(string path)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        StorePath = path;
        return this;
    }

    /// <summary>Sets the build label, for example a semantic version or commit SHA.</summary>
    public QueryLedgerOptions Build(string label)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(label);
        BuildLabel = label.Trim();
        return this;
    }

    /// <summary>Enables or disables the stack-walk fallback.</summary>
    public QueryLedgerOptions StackWalk(bool enabled)
    {
        StackWalkEnabled = enabled;
        return this;
    }

    /// <summary>Enables or disables the SQL comment carrying the fingerprint.</summary>
    public QueryLedgerOptions Comment(bool enabled)
    {
        CommentEnabled = enabled;
        return this;
    }

    /// <summary>
    /// Enables or disables folding of single-value equality into the <c>IN (?...)</c> shape, so a one-element
    /// <c>Contains</c> shares a fingerprint with longer lists. Off by default; changing it alters fingerprints.
    /// </summary>
    public QueryLedgerOptions FoldSingleValueEquality(bool enabled)
    {
        FoldSingleValueEqualityEnabled = enabled;
        return this;
    }

    /// <summary>
    /// Strips the given directory prefix from captured file paths so ledgers match across machines.
    /// A relative root is resolved against the current directory at the time of this call.
    /// </summary>
    public QueryLedgerOptions RelativeTo(string sourceRoot)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(sourceRoot);
        SourceRoot = IsAbsoluteRoot(sourceRoot) ? sourceRoot : Path.GetFullPath(sourceRoot);
        return this;
    }

    internal static bool IsDriveRooted(string root) =>
        root.Length >= 3 && char.IsAsciiLetter(root[0]) && root[1] == ':' && (root[2] == '\\' || root[2] == '/');

    private static bool IsAbsoluteRoot(string root) =>
        root[0] is '/' or '\\' || IsDriveRooted(root);

    /// <summary>Skips stack frames whose declaring type starts with the given prefix (for example a repository base layer).</summary>
    public QueryLedgerOptions IgnoreNamespace(string prefix)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(prefix);
        _ignored.Add(prefix);
        return this;
    }

    /// <summary>Treats types starting with the given prefix as user code during the stack walk.</summary>
    public QueryLedgerOptions IncludeNamespace(string prefix)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(prefix);
        _included.Add(prefix);
        return this;
    }
}
