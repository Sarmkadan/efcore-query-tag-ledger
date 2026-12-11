using System.Globalization;
using System.Text;

namespace EfCoreQueryTagLedger;

/// <summary>
/// Renders a <see cref="LedgerDiffResult"/> as Markdown (for PR comments) or plain text (for logs).
/// </summary>
public static class DiffFormatter
{
    /// <summary>
    /// Formats the diff in the given format: <c>markdown</c> or <c>text</c>.
    /// </summary>
    public static string Format(LedgerDiffResult diff, string format)
    {
        ArgumentNullException.ThrowIfNull(diff);
        ArgumentNullException.ThrowIfNull(format);
        return format.ToLowerInvariant() switch
        {
            "markdown" or "md" => Markdown(diff),
            "text" or "txt" => Text(diff),
            _ => throw new ArgumentException($"Unknown format '{format}'. Use 'markdown' or 'text'.", nameof(format)),
        };
    }

    /// <summary>Renders the diff as GitHub-flavoured Markdown.</summary>
    public static string Markdown(LedgerDiffResult diff)
    {
        ArgumentNullException.ThrowIfNull(diff);
        var sb = new StringBuilder();
        var ci = CultureInfo.InvariantCulture;
        sb.Append(ci, $"## Query ledger: {InlineCode(diff.From)} -> {InlineCode(diff.To)}").Append('\n').Append('\n');
        if (!diff.HasChanges)
        {
            sb.Append(ci, $"No query shape changes ({diff.Unchanged} unchanged call sites).").Append('\n');
            return sb.ToString();
        }

        sb.Append(ci, $"| Added | Removed | Changed | Unchanged |\n|---:|---:|---:|---:|\n| {diff.Added.Count} | {diff.Removed.Count} | {diff.Changed.Count} | {diff.Unchanged} |\n");
        Section(sb, "Added", diff.Added, c => c.After, null);
        Section(sb, "Removed", diff.Removed, c => c.Before, null);
        Section(sb, "Changed", diff.Changed, c => c.Before, c => c.After);
        return sb.ToString();
    }

    /// <summary>Renders the diff as plain text.</summary>
    public static string Text(LedgerDiffResult diff)
    {
        ArgumentNullException.ThrowIfNull(diff);
        var sb = new StringBuilder();
        var ci = CultureInfo.InvariantCulture;
        sb.Append(ci, $"Query ledger {diff.From} -> {diff.To}: {diff.Added.Count} added, {diff.Removed.Count} removed, {diff.Changed.Count} changed, {diff.Unchanged} unchanged\n");
        foreach (var change in diff.Changes)
        {
            var marker = change.Kind switch
            {
                ShapeChangeKind.Added => "+",
                ShapeChangeKind.Removed => "-",
                _ => "~",
            };
            sb.Append(ci, $"{marker} {Label(change)}\n");
            foreach (var e in change.Before)
            {
                sb.Append(ci, $"    before [{e.Fingerprint}] {e.NormalizedSql}\n");
            }

            foreach (var e in change.After)
            {
                sb.Append(ci, $"    after  [{e.Fingerprint}] {e.NormalizedSql}\n");
            }
        }

        return sb.ToString();
    }

    private static void Section(
        StringBuilder sb,
        string title,
        IReadOnlyList<ShapeChange> changes,
        Func<ShapeChange, IReadOnlyList<LedgerEntry>> first,
        Func<ShapeChange, IReadOnlyList<LedgerEntry>>? second)
    {
        if (changes.Count == 0)
        {
            return;
        }

        var ci = CultureInfo.InvariantCulture;
        sb.Append('\n').Append(ci, $"### {title}\n");
        foreach (var change in changes)
        {
            sb.Append('\n').Append(ci, $"**{InlineCode(Label(change))}**\n\n");
            if (second is null)
            {
                Block(sb, first(change));
            }
            else
            {
                sb.Append("Before:\n\n");
                Block(sb, first(change));
                sb.Append("After:\n\n");
                Block(sb, second(change));
            }
        }
    }

    private static void Block(StringBuilder sb, IReadOnlyList<LedgerEntry> entries)
    {
        var fence = FenceFor(entries.Select(e => e.NormalizedSql));
        sb.Append(fence).Append("sql\n");
        foreach (var e in entries)
        {
            sb.Append(CultureInfo.InvariantCulture, $"-- {e.Fingerprint} (hits: {e.HitCount}, first seen: {e.FirstSeenBuild})\n{e.NormalizedSql}\n");
        }

        sb.Append(fence).Append("\n\n");
    }

    /// <summary>
    /// Wraps text in a code span whose delimiter is one backtick longer than the longest run in the text.
    /// Line breaks become spaces so the span stays on one line.
    /// </summary>
    private static string InlineCode(string text)
    {
        var flat = text.ReplaceLineEndings(" ");
        var delimiter = new string('`', LongestBacktickRun(flat) + 1);
        var pad = flat.StartsWith('`') || flat.EndsWith('`') ? " " : string.Empty;
        return delimiter + pad + flat + pad + delimiter;
    }

    /// <summary>Returns a backtick fence of at least three backticks that is longer than any backtick run in the contents.</summary>
    private static string FenceFor(IEnumerable<string> contents)
    {
        var longest = 0;
        foreach (var content in contents)
        {
            longest = Math.Max(longest, LongestBacktickRun(content));
        }

        return new string('`', Math.Max(3, longest + 1));
    }

    private static int LongestBacktickRun(string text)
    {
        var longest = 0;
        var current = 0;
        foreach (var ch in text)
        {
            current = ch == '`' ? current + 1 : 0;
            longest = Math.Max(longest, current);
        }

        return longest;
    }

    private static string Label(ShapeChange change) =>
        string.IsNullOrEmpty(change.Location) ? change.SiteKey : $"{change.Location} ({change.SiteKey})";
}
