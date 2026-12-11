using System.Diagnostics;
using System.Globalization;
using System.Reflection;
using System.Text.RegularExpressions;

namespace EfCoreQueryTagLedger;

/// <summary>
/// Resolves the call site of a command, first from a <see cref="QueryableCallSiteExtensions.TagCallSite{T}"/> tag
/// embedded in the SQL, then (optionally) by walking the current stack.
/// </summary>
public sealed partial class CallSiteResolver
{
    private static readonly string[] _frameworkPrefixes =
    [
        "System.", "Microsoft.", "Xunit", "Castle.", "Npgsql", "Pomelo.",
    ];

    private readonly QueryLedgerOptions _options;

    /// <summary>
    /// Initializes a new instance of the <see cref="CallSiteResolver"/> class.
    /// </summary>
    public CallSiteResolver(QueryLedgerOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        _options = options;
    }

    /// <summary>
    /// Resolves the call site for the given command text, or returns <see langword="null"/> when none can be found.
    /// </summary>
    public CallSite? Resolve(string commandText)
    {
        ArgumentNullException.ThrowIfNull(commandText);
        var tagged = FromTag(commandText);
        if (tagged is not null)
        {
            return tagged;
        }

        return _options.StackWalkEnabled ? FromStack(new StackTrace(1, true)) : null;
    }

    /// <summary>
    /// Parses the call-site tag that <c>TagCallSite</c> places in the SQL comment header.
    /// When several tags are present (composed queries), the last one wins as the outermost call.
    /// Only the leading comment header is scanned, so text inside SQL literals or after the statement is ignored.
    /// A tag whose line number does not fit in an <see cref="int"/> is treated as absent.
    /// </summary>
    public CallSite? FromTag(string commandText)
    {
        ArgumentNullException.ThrowIfNull(commandText);
        CallSite? result = null;
        using var reader = new StringReader(commandText);
        string? text;
        while ((text = reader.ReadLine()) is not null)
        {
            if (string.IsNullOrWhiteSpace(text))
            {
                continue;
            }

            if (!text.StartsWith("--", StringComparison.Ordinal))
            {
                break;
            }

            var match = TagRegex().Match(text);
            if (match.Success && int.TryParse(match.Groups["line"].Value, CultureInfo.InvariantCulture, out var line))
            {
                result = new CallSite(TrimPath(match.Groups["file"].Value), line, match.Groups["member"].Value);
            }
        }

        return result;
    }

    /// <summary>
    /// Finds the first stack frame that belongs to user code and has source information.
    /// </summary>
    public CallSite? FromStack(StackTrace trace)
    {
        ArgumentNullException.ThrowIfNull(trace);
        foreach (var frame in trace.GetFrames())
        {
            var method = frame.GetMethod();
            var file = frame.GetFileName();
            if (method is null || string.IsNullOrEmpty(file) || frame.GetFileLineNumber() <= 0)
            {
                continue;
            }

            if (IsIgnored(method))
            {
                continue;
            }

            return new CallSite(TrimPath(file), frame.GetFileLineNumber(), MemberName(method));
        }

        return null;
    }

    internal string TrimPath(string path)
    {
        var normalized = path.Replace('\\', '/');
        if (_options.SourceRoot is { Length: > 0 } root)
        {
            var normalizedRoot = root.Replace('\\', '/').TrimEnd('/') + "/";
            // Windows drive roots are case-insensitive; Unix roots are compared exactly.
            var comparison = QueryLedgerOptions.IsDriveRooted(root) ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
            if (normalized.StartsWith(normalizedRoot, comparison))
            {
                return normalized[normalizedRoot.Length..];
            }
        }

        // Deterministic CI builds map sources to "/_/<repo-relative path>".
        if (normalized.StartsWith("/_/", StringComparison.Ordinal))
        {
            return normalized[3..];
        }

        var slash = normalized.LastIndexOf('/');
        return slash >= 0 ? normalized[(slash + 1)..] : normalized;
    }

    private bool IsIgnored(MethodBase method)
    {
        if (method.DeclaringType?.Assembly == typeof(CallSiteResolver).Assembly)
        {
            return true;
        }

        var typeName = method.DeclaringType?.FullName ?? string.Empty;
        foreach (var prefix in _frameworkPrefixes)
        {
            if (MatchesNamespace(typeName, prefix) && !IsAllowed(typeName))
            {
                return true;
            }
        }

        foreach (var prefix in _options.IgnoredNamespaces)
        {
            if (MatchesNamespace(typeName, prefix))
            {
                return true;
            }
        }

        return false;
    }

    private bool IsAllowed(string typeName)
    {
        foreach (var prefix in _options.IncludedNamespaces)
        {
            if (MatchesNamespace(typeName, prefix))
            {
                return true;
            }
        }

        return false;
    }

    // A prefix without a trailing dot must end on a namespace or nested-type boundary,
    // so "Xunit" matches "Xunit.Sdk.X" and "Xunit+Nested" but not "XunitHelpers.Probe".
    private static bool MatchesNamespace(string typeName, string prefix)
    {
        if (prefix.EndsWith('.'))
        {
            return typeName.StartsWith(prefix, StringComparison.Ordinal);
        }

        if (!typeName.StartsWith(prefix, StringComparison.Ordinal))
        {
            return false;
        }

        return typeName.Length == prefix.Length || typeName[prefix.Length] is '.' or '+';
    }

    // The reported member is the source method that wrote the query, not the compiler-generated frame:
    //   <LoadAsync>d__3.MoveNext         async or iterator state machine -> LoadAsync
    //   <Main>b__0_1                     lambda                          -> Main
    //   <Outer>g__Inner|0_0              local function                  -> Outer
    //   <<Outer>g__Inner|0_0>d__1.MoveNext  async local function         -> Outer
    // Generated names nest, so the outermost <...> group is unwrapped until a plain name remains. The group is
    // matched by depth, not by the first '>', because the inner group contains '>' itself.
    private static string MemberName(MethodBase method)
    {
        var name = method.Name;
        var type = method.DeclaringType;
        if (name == "MoveNext" && type is not null && type.Name.StartsWith('<'))
        {
            name = type.Name;
        }

        while (name.StartsWith('<') && EnclosingGroup(name) is { Length: > 0 } inner)
        {
            name = inner;
        }

        return name;
    }

    // Returns the text between the leading '<' and its matching '>', or null when the group is not closed.
    private static string? EnclosingGroup(string name)
    {
        var depth = 0;
        for (var i = 0; i < name.Length; i++)
        {
            if (name[i] == '<')
            {
                depth++;
            }
            else if (name[i] == '>' && --depth == 0)
            {
                return name[1..i];
            }
        }

        return null;
    }

    [GeneratedRegex(@"^--\s*ledger-site: (?<file>.*)\|(?<line>\d+)\|(?<member>[^\r\n]*?)\s*$")]
    private static partial Regex TagRegex();
}
