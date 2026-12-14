using System.Text;

namespace UnderTheHood.Services;

public enum TokenKind
{
    Plain,
    Keyword,
    Type,
    String,
    Number,
    Comment,
    Preprocessor,
}

public readonly record struct Token(TokenKind Kind, string Text);

/// <summary>
/// A small, dependency-free C# tokenizer for code samples. It is not a full lexer,
/// but it handles comments, regular/verbatim/interpolated/raw strings, chars, numbers and keywords.
/// </summary>
public static class CSharpHighlighter
{
    private static readonly HashSet<string> Keywords = new(StringComparer.Ordinal)
    {
        "abstract", "as", "async", "await", "base", "break", "case", "catch", "checked", "class", "const",
        "continue", "default", "delegate", "do", "else", "enum", "event", "explicit", "extern", "false",
        "finally", "fixed", "for", "foreach", "get", "goto", "if", "implicit", "in", "init", "interface",
        "internal", "is", "lock", "namespace", "new", "null", "operator", "out", "override", "params",
        "partial", "private", "protected", "public", "readonly", "record", "ref", "required", "return",
        "sealed", "set", "sizeof", "stackalloc", "static", "struct", "switch", "this", "throw", "true",
        "try", "typeof", "unchecked", "unsafe", "using", "var", "virtual", "volatile", "when", "where",
        "while", "with", "yield", "and", "or", "not", "global", "file", "scoped", "nameof", "value",
    };

    private static readonly HashSet<string> BuiltInTypes = new(StringComparer.Ordinal)
    {
        "bool", "byte", "sbyte", "char", "decimal", "double", "float", "int", "uint", "long", "ulong",
        "short", "ushort", "object", "string", "void", "dynamic", "nint", "nuint",
    };

    public static IReadOnlyList<Token> Tokenize(string code)
    {
        var tokens = new List<Token>();
        var plain = new StringBuilder();
        var i = 0;

        void Flush()
        {
            if (plain.Length > 0)
            {
                tokens.Add(new Token(TokenKind.Plain, plain.ToString()));
                plain.Clear();
            }
        }

        void Emit(TokenKind kind, int start, int end)
        {
            Flush();
            tokens.Add(new Token(kind, code[start..end]));
        }

        while (i < code.Length)
        {
            var c = code[i];
            var next = i + 1 < code.Length ? code[i + 1] : '\0';

            if (c == '/' && next == '/')
            {
                var end = code.IndexOf('\n', i);
                end = end < 0 ? code.Length : end;
                Emit(TokenKind.Comment, i, end);
                i = end;
            }
            else if (c == '/' && next == '*')
            {
                var end = code.IndexOf("*/", i + 2, StringComparison.Ordinal);
                end = end < 0 ? code.Length : end + 2;
                Emit(TokenKind.Comment, i, end);
                i = end;
            }
            else if (c == '#' && IsLineStart(code, i))
            {
                var end = code.IndexOf('\n', i);
                end = end < 0 ? code.Length : end;
                Emit(TokenKind.Preprocessor, i, end);
                i = end;
            }
            else if (StartsString(code, i, out var prefixLength))
            {
                var end = ScanString(code, i, prefixLength);
                Emit(TokenKind.String, i, end);
                i = end;
            }
            else if (c == '\'')
            {
                var end = i + 1;
                while (end < code.Length && code[end] != '\'' && code[end] != '\n')
                {
                    end += code[end] == '\\' ? 2 : 1;
                }
                end = Math.Min(end + 1, code.Length);
                Emit(TokenKind.String, i, end);
                i = end;
            }
            else if (char.IsDigit(c) && (i == 0 || !IsIdentifierChar(code[i - 1])))
            {
                var end = i + 1;
                while (end < code.Length && (char.IsLetterOrDigit(code[end]) || code[end] == '_' ||
                       (code[end] == '.' && end + 1 < code.Length && char.IsDigit(code[end + 1]))))
                {
                    end++;
                }
                Emit(TokenKind.Number, i, end);
                i = end;
            }
            else if (char.IsLetter(c) || c == '_' || (c == '@' && next != '"' && (char.IsLetter(next) || next == '_')))
            {
                var end = i + 1;
                while (end < code.Length && IsIdentifierChar(code[end]))
                {
                    end++;
                }
                var word = code[i..end];
                if (word.StartsWith('@'))
                {
                    plain.Append(word);
                }
                else if (BuiltInTypes.Contains(word))
                {
                    Emit(TokenKind.Keyword, i, end);
                }
                else if (Keywords.Contains(word))
                {
                    Emit(TokenKind.Keyword, i, end);
                }
                else if (char.IsUpper(word[0]))
                {
                    Emit(TokenKind.Type, i, end);
                }
                else
                {
                    plain.Append(word);
                }
                i = end;
            }
            else
            {
                plain.Append(c);
                i++;
            }
        }

        Flush();
        return tokens;
    }

    private static bool IsIdentifierChar(char c) => char.IsLetterOrDigit(c) || c == '_';

    private static bool IsLineStart(string code, int index)
    {
        for (var j = index - 1; j >= 0; j--)
        {
            if (code[j] == '\n') return true;
            if (!char.IsWhiteSpace(code[j])) return false;
        }
        return true;
    }

    /// <summary>Detects ", @", $", $@", @$", """ and $""" openings.</summary>
    private static bool StartsString(string code, int i, out int prefixLength)
    {
        prefixLength = 0;
        var j = i;
        while (j < code.Length && j - i < 2 && (code[j] == '$' || code[j] == '@'))
        {
            j++;
        }
        if (j < code.Length && code[j] == '"')
        {
            prefixLength = j - i;
            return true;
        }
        return false;
    }

    private static int ScanString(string code, int start, int prefixLength)
    {
        var prefix = code.Substring(start, prefixLength);
        var quoteStart = start + prefixLength;
        var verbatim = prefix.Contains('@');

        // Raw string literal: three or more quotes, closed by the same number.
        var quotes = 0;
        while (quoteStart + quotes < code.Length && code[quoteStart + quotes] == '"')
        {
            quotes++;
        }
        if (quotes >= 3)
        {
            var close = new string('"', quotes);
            var end = code.IndexOf(close, quoteStart + quotes, StringComparison.Ordinal);
            return end < 0 ? code.Length : end + quotes;
        }

        var i = quoteStart + 1;
        while (i < code.Length)
        {
            var c = code[i];
            if (verbatim)
            {
                if (c == '"')
                {
                    if (i + 1 < code.Length && code[i + 1] == '"')
                    {
                        i += 2;
                        continue;
                    }
                    return i + 1;
                }
            }
            else
            {
                if (c == '\\')
                {
                    i += 2;
                    continue;
                }
                if (c == '"' || c == '\n')
                {
                    return i + 1;
                }
            }
            i++;
        }
        return code.Length;
    }
}
