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
    public static string Normalize(string sql) => Normalize(sql, new SqlNormalizerSettings());

    /// <summary>
    /// Normalizes the given SQL text using the given settings.
    /// </summary>
    public static string Normalize(string sql, SqlNormalizerSettings settings)
    {
        ArgumentNullException.ThrowIfNull(sql);
        ArgumentNullException.ThrowIfNull(settings);
        var tokens = Fold(FoldUnarySigns(Tokenize(sql)), settings.FoldSingleValueEquality);
        return Join(tokens);
    }

    internal static List<string> Tokenize(string sql)
    {
        var tokens = new List<string>();
        var i = 0;
        var previousEnd = -1;
        while (i < sql.Length)
        {
            var emitted = tokens.Count;
            var c = sql[i];
            if (char.IsWhiteSpace(c))
            {
                i++;
            }
            else if ((c == '-' && Peek(sql, i + 1) == '-') || (c == '#' && IsHashComment(sql, i)))
            {
                while (i < sql.Length && sql[i] != '\n')
                {
                    i++;
                }
            }
            else if (c == '/' && Peek(sql, i + 1) == '*')
            {
                i = SkipBlockComment(sql, i);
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
            else if (c == '[' && IsArrayBracket(tokens, previousEnd, i))
            {
                tokens.Add("[");
                i++;
            }
            else if (c == '[')
            {
                var end = SkipBracketIdentifier(sql, i);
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
            else if (c == '$' && DollarQuoteTag(sql, i) is { Length: > 0 } tag)
            {
                var close = sql.IndexOf(tag, i + tag.Length, StringComparison.Ordinal);
                i = close < 0 ? sql.Length : close + tag.Length;
                tokens.Add(Placeholder);
            }
            else if (c == '$' && (char.IsLetter(Peek(sql, i + 1)) || Peek(sql, i + 1) == '_'))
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
                var end = SkipIdentifier(sql, i);
                var word = sql[i..end];
                if (word.Length == 1 && "NnEeXx".Contains(word[0], StringComparison.Ordinal) && Peek(sql, end) == '\'')
                {
                    // Postgres escape strings (E'...') treat a backslash as an escape character; other prefixes do not.
                    i = word[0] is 'E' or 'e' ? SkipQuotedWithBackslash(sql, end) : SkipQuoted(sql, end, '\'');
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

            if (tokens.Count > emitted)
            {
                previousEnd = i;
            }
        }

        return tokens;
    }

    // "[" right after ARRAY, or right after a word, quoted identifier, ")" or "]" with no gap, is an array
    // constructor or subscript; its contents are tokenized as ordinary SQL so literals become placeholders.
    private static bool IsArrayBracket(List<string> tokens, int previousEnd, int index)
    {
        if (tokens.Count == 0)
        {
            return false;
        }

        var previous = tokens[^1];
        if (previous == "ARRAY")
        {
            return true;
        }

        if (previousEnd != index)
        {
            return false;
        }

        return previous is ")" or "]"
            || (previous.Length > 0 && IsWordChar(previous[0]))
            || (previous.Length > 1 && previous[0] is '"' or '`' or '[');
    }

    // Tokens after which a "-" or "+" starts an operand, so a sign directly before a placeholder is part of the literal.
    private static readonly HashSet<string> UnarySignPrecedingTokens = new(StringComparer.Ordinal)
    {
        "(", ",", "=", "<>", "!=", "<", ">", "<=", ">=", "AND", "OR", "NOT", "WHEN", "THEN", "ELSE", "BETWEEN",
        "SELECT", "WHERE", "ON", "LIMIT", "OFFSET", "RETURN", "RETURNING", "BY", "IN", "||", "*", "/", "%", "+", "-",
    };

    // Collapses a sign and the placeholder after it into one placeholder when the sign is unary, so "> -1" and "> 1"
    // share a shape. After an operand ("?", ")", a quoted identifier or a word outside the list) the sign is binary subtraction and is kept.
    internal static List<string> FoldUnarySigns(List<string> tokens)
    {
        var result = new List<string>(tokens.Count);
        for (var i = 0; i < tokens.Count; i++)
        {
            if (tokens[i] is "-" or "+"
                && i + 1 < tokens.Count && tokens[i + 1] == Placeholder
                && (result.Count == 0 || UnarySignPrecedingTokens.Contains(result[^1])))
            {
                result.Add(Placeholder);
                i++;
                continue;
            }

            result.Add(tokens[i]);
        }

        return result;
    }

    internal static List<string> Fold(List<string> tokens, bool foldSingleValueEquality)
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

            if (foldSingleValueEquality && IsSingleValueEquality(tokens, result, i))
            {
                result.Add("IN");
                result.Add(FoldedList);
                i++;
                continue;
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

    // Matches "<column> = ?" where the column is a plain or qualified identifier that starts a predicate,
    // and the placeholder ends the comparison. SET assignments and computed expressions are left alone.
    private static bool IsSingleValueEquality(List<string> tokens, List<string> result, int i)
    {
        if (tokens[i] != "=" || i + 1 >= tokens.Count || tokens[i + 1] != Placeholder)
        {
            return false;
        }

        var n = result.Count;
        var start = n >= 3 && result[n - 2] == "." && IsIdentifier(result[n - 3]) && IsIdentifier(result[n - 1])
            ? n - 3
            : n >= 1 && IsIdentifier(result[n - 1]) ? n - 1 : -1;
        if (start < 1 || !IsPredicateStart(result[start - 1]))
        {
            return false;
        }

        if (i + 2 == tokens.Count)
        {
            return true;
        }

        return tokens[i + 2] is ")" or "," or ";" or "AND" or "OR" or "ORDER" or "GROUP" or "HAVING" or "LIMIT" or "UNION";
    }

    private static bool IsIdentifier(string token)
    {
        if (token is "" || token is "NULL" or "TRUE" or "FALSE")
        {
            return false;
        }

        return token[0] is '"' or '`' or '[' || char.IsLetter(token[0]) || token[0] is '_' or '#';
    }

    private static bool IsPredicateStart(string token) => token is "WHERE" or "AND" or "OR" or "ON" or "HAVING" or "WHEN" or "(";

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

    // Unquoted identifiers may contain "$" after their first character (Postgres, MySQL, SQL Server), so "item$id" is one word.
    private static int SkipIdentifier(string s, int i)
    {
        while (i < s.Length && (IsWordChar(s[i]) || s[i] == '$'))
        {
            i++;
        }

        return i;
    }

    // MySQL "#" starts a line comment when followed by whitespace or the end of input. SQL Server temp tables
    // ("#Recent") have no space after "#", so they stay identifiers.
    private static bool IsHashComment(string s, int i) => i + 1 >= s.Length || char.IsWhiteSpace(s[i + 1]);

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

    // Escape-string literal: a backslash escapes the next character, a doubled quote is still an escaped quote.
    private static int SkipQuotedWithBackslash(string s, int start)
    {
        var i = start + 1;
        while (i < s.Length)
        {
            if (s[i] == '\\')
            {
                i += 2;
                continue;
            }

            if (s[i] == '\'')
            {
                if (Peek(s, i + 1) == '\'')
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

    // Returns the Postgres dollar-quote delimiter opening at start ("$$" or "$tag$"), or empty when "$" does not open one.
    private static string DollarQuoteTag(string s, int start)
    {
        var i = start + 1;
        if (Peek(s, i) == '$')
        {
            return "$$";
        }

        if (!(char.IsLetter(Peek(s, i)) || Peek(s, i) == '_'))
        {
            return string.Empty;
        }

        i = SkipWord(s, i);
        return Peek(s, i) == '$' ? s[start..(i + 1)] : string.Empty;
    }

    // Block comments nest in Postgres and SQL Server; the comment ends where its opening count returns to zero.
    private static int SkipBlockComment(string s, int start)
    {
        var depth = 0;
        var i = start;
        while (i < s.Length)
        {
            if (s[i] == '/' && Peek(s, i + 1) == '*')
            {
                depth++;
                i += 2;
            }
            else if (s[i] == '*' && Peek(s, i + 1) == '/')
            {
                depth--;
                i += 2;
                if (depth == 0)
                {
                    return i;
                }
            }
            else
            {
                i++;
            }
        }

        return s.Length;
    }

    // A bracket-quoted identifier ends at the first "]" that is not doubled ("]]" is an escaped bracket).
    private static int SkipBracketIdentifier(string s, int start)
    {
        var i = start + 1;
        while (i < s.Length)
        {
            if (s[i] == ']')
            {
                if (Peek(s, i + 1) == ']')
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
