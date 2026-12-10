using System.Text;

namespace EfCoreQueryTagLedger;

/// <summary>
/// Reduces SQL to its shape: comments, literals and parameter names are removed, whitespace is collapsed,
/// unquoted words are upper-cased and <c>IN (...)</c> lists are folded to a single placeholder.
/// </summary>
public static class SqlNormalizer
{
    /// <summary>The placeholder that replaces literals and parameters.</summary>
    public const string Placeholder = "?";

    /// <summary>The token that replaces a folded <c>IN</c> list.</summary>
    public const string FoldedList = "(?...)";

    /// <summary>
    /// Normalizes the given SQL text.
    /// </summary>
    public static string Normalize(string sql)
    {
        ArgumentNullException.ThrowIfNull(sql);
        var tokens = Fold(Tokenize(sql));
        return Join(tokens);
    }

    internal static List<string> Tokenize(string sql)
    {
        var tokens = new List<string>();
        var i = 0;
        while (i < sql.Length)
        {
            var c = sql[i];
            if (char.IsWhiteSpace(c))
            {
                i++;
            }
            else if (c == '-' && Peek(sql, i + 1) == '-')
            {
                while (i < sql.Length && sql[i] != '\n')
                {
                    i++;
                }
            }
            else if (c == '/' && Peek(sql, i + 1) == '*')
            {
                var end = sql.IndexOf("*/", i + 2, StringComparison.Ordinal);
                i = end < 0 ? sql.Length : end + 2;
            }
            else if (c == '\'')
            {
                i = SkipQuoted(sql, i, '\'');
                tokens.Add(Placeholder);
            }
            else if (c is '"' or '`')
            {
                var end = SkipQuoted(sql, i, c);
                tokens.Add(sql[i..end]);
                i = end;
            }
            else if (c == '[')
            {
                var end = sql.IndexOf(']', i + 1);
                end = end < 0 ? sql.Length : end + 1;
                tokens.Add(sql[i..end]);
                i = end;
            }
            else if (char.IsDigit(c))
            {
                i = SkipNumber(sql, i);
                tokens.Add(Placeholder);
            }
            else if (c == '@' && Peek(sql, i + 1) != '@' && IsWordChar(Peek(sql, i + 1)))
            {
                i = SkipWord(sql, i + 1);
                tokens.Add(Placeholder);
            }
            else if (c == '@' && Peek(sql, i + 1) == '@')
            {
                var end = SkipWord(sql, i + 2);
                tokens.Add(sql[i..end].ToUpperInvariant());
                i = end;
            }
            else if (c == ':' && Peek(sql, i + 1) == ':')
            {
                tokens.Add("::");
                i += 2;
            }
            else if (c == ':' && char.IsLetter(Peek(sql, i + 1)))
            {
                i = SkipWord(sql, i + 1);
                tokens.Add(Placeholder);
            }
            else if (c == '$' && char.IsDigit(Peek(sql, i + 1)))
            {
                i = SkipWord(sql, i + 1);
                tokens.Add(Placeholder);
            }
            else if (c == '?')
            {
                tokens.Add(Placeholder);
                i++;
            }
            else if (IsWordChar(c))
            {
                var end = SkipWord(sql, i);
                var word = sql[i..end];
                if (word.Length == 1 && "NnEeXx".Contains(word[0], StringComparison.Ordinal) && Peek(sql, end) == '\'')
                {
                    i = SkipQuoted(sql, end, '\'');
                    tokens.Add(Placeholder);
                }
                else
                {
                    tokens.Add(word.ToUpperInvariant());
                    i = end;
                }
            }
            else
            {
                var two = i + 1 < sql.Length ? sql.Substring(i, 2) : string.Empty;
                if (two is "<=" or ">=" or "<>" or "!=" or "||")
                {
                    tokens.Add(two);
                    i += 2;
                }
                else
                {
                    tokens.Add(c.ToString());
                    i++;
                }
            }
        }

        return tokens;
    }

    internal static List<string> Fold(List<string> tokens)
    {
        var result = new List<string>(tokens.Count);
        for (var i = 0; i < tokens.Count; i++)
        {
            if (tokens[i] == "IN" && i + 1 < tokens.Count && tokens[i + 1] == "(")
            {
                var end = MatchPlaceholderList(tokens, i + 2);
                if (end > 0)
                {
                    result.Add("IN");
                    result.Add(FoldedList);
                    i = end;
                    continue;
                }
            }

            // A trailing semicolon does not change the query shape.
            if (tokens[i] == ";" && i == tokens.Count - 1)
            {
                continue;
            }

            result.Add(tokens[i]);
        }

        return result;
    }

    private static int MatchPlaceholderList(List<string> tokens, int start)
    {
        var i = start;
        var expectValue = true;
        while (i < tokens.Count)
        {
            var t = tokens[i];
            if (expectValue)
            {
                if (t == Placeholder)
                {
                    expectValue = false;
                }
                else if (t == "-" && i + 1 < tokens.Count && tokens[i + 1] == Placeholder)
                {
                    i++;
                    expectValue = false;
                }
                else if (t == "NULL")
                {
                    expectValue = false;
                }
                else
                {
                    return -1;
                }
            }
            else if (t == ",")
            {
                expectValue = true;
            }
            else if (t == ")")
            {
                return i;
            }
            else
            {
                return -1;
            }

            i++;
        }

        return -1;
    }

    private static string Join(List<string> tokens)
    {
        var sb = new StringBuilder();
        string? previous = null;
        foreach (var t in tokens)
        {
            if (previous is not null && NeedsSpace(previous, t))
            {
                sb.Append(' ');
            }

            sb.Append(t);
            previous = t;
        }

        return sb.ToString();
    }

    private static bool NeedsSpace(string previous, string current) =>
        current is not ("," or ")" or "." or "::") && previous is not ("(" or "." or "::");

    private static char Peek(string s, int index) => index < s.Length ? s[index] : '\0';

    private static bool IsWordChar(char c) => char.IsLetterOrDigit(c) || c is '_' or '#';

    private static int SkipWord(string s, int i)
    {
        while (i < s.Length && IsWordChar(s[i]))
        {
            i++;
        }

        return i;
    }

    private static int SkipQuoted(string s, int start, char quote)
    {
        var i = start + 1;
        while (i < s.Length)
        {
            if (s[i] == quote)
            {
                if (Peek(s, i + 1) == quote)
                {
                    i += 2;
                    continue;
                }

                return i + 1;
            }

            i++;
        }

        return s.Length;
    }

    private static int SkipNumber(string s, int i)
    {
        if (s[i] == '0' && Peek(s, i + 1) is 'x' or 'X')
        {
            return SkipWord(s, i + 2);
        }

        while (i < s.Length && (char.IsDigit(s[i]) || s[i] == '.'))
        {
            i++;
        }

        if (i < s.Length && s[i] is 'e' or 'E')
        {
            var j = i + 1;
            if (Peek(s, j) is '+' or '-')
            {
                j++;
            }

            if (char.IsDigit(Peek(s, j)))
            {
                i = j;
                while (i < s.Length && char.IsDigit(s[i]))
                {
                    i++;
                }
            }
        }

        return i;
    }
}
