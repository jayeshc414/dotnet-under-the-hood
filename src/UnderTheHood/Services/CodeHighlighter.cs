using System.Text;

namespace UnderTheHood.Services;

/// <summary>
/// Colours code samples in the languages the lessons use. C# has its own tokenizer; the others are small scanners that
/// know comments, strings, numbers and keywords, which is enough to read by. Every token keeps its text, so joining
/// them always gives the code back.
/// </summary>
public static class CodeHighlighter
{
    public static readonly IReadOnlySet<string> Languages = new HashSet<string>(StringComparer.Ordinal)
    {
        "csharp", "razor", "ts", "tsx", "css", "html", "xml", "json", "yaml", "hcl", "bicep", "sql", "shell", "ini", "text",
    };

    private static readonly HashSet<string> ScriptKeywords = new(StringComparer.Ordinal)
    {
        "abstract", "any", "as", "async", "await", "boolean", "break", "case", "catch", "class", "const", "continue", "debugger",
        "declare", "default", "delete", "do", "else", "enum", "export", "extends", "false", "finally", "for", "from", "function",
        "get", "if", "implements", "import", "in", "infer", "instanceof", "interface", "is", "keyof", "let", "never", "new", "null",
        "number", "of", "private", "protected", "public", "readonly", "return", "satisfies", "set", "static", "string", "super",
        "switch", "this", "throw", "true", "try", "type", "typeof", "undefined", "unknown", "using", "var", "void", "while", "with", "yield",
    };

    /// <summary>Words that open a block or a declaration, so they only count at the start of a line.</summary>
    private static readonly HashSet<string> Openers = new(StringComparer.Ordinal)
    {
        // Terraform
        "check", "content", "data", "dynamic", "ephemeral", "import", "lifecycle", "locals", "mock_provider", "module", "moved", "output",
        "provider", "provisioner", "removed", "required_providers", "resource", "run", "terraform", "variable",
        // Bicep
        "extension", "func", "metadata", "param", "targetScope", "type", "using", "var",
    };

    /// <summary>SQL doesn't care about upper and lower case. Types and joins count as keywords; functions are known by their bracket.</summary>
    private static readonly HashSet<string> SqlKeywords = new(StringComparer.OrdinalIgnoreCase)
    {
        "add", "after", "all", "alter", "and", "any", "apply", "as", "asc", "begin", "between", "bigint", "bit", "break", "by", "case", "catch", "char",
        "check", "clustered", "collate", "column", "commit", "constraint", "create", "cross", "cursor", "database", "date", "datetime", "datetime2",
        "datetimeoffset", "decimal", "declare", "default", "delete", "deleted", "desc", "distinct", "drop", "else", "end", "escape", "except", "exec",
        "execute", "exists", "explain", "fetch", "first", "float", "for", "foreign", "from", "full", "function", "go", "grant", "group", "having",
        "identity", "if", "ignore", "in", "include", "index", "inner", "insert", "inserted", "int", "integer", "intersect", "into", "is", "isolation",
        "join", "key", "left", "level", "like", "limit", "matched", "merge", "money", "next", "nocount", "nolock", "nonclustered", "not", "null",
        "numeric", "nvarchar", "of", "off", "offset", "on", "only", "or", "order", "outer", "output", "over", "partition", "primary", "print", "proc",
        "procedure", "real", "references", "returning", "returns", "revoke", "right", "rollback", "row", "rows", "schema", "select", "set", "smallint",
        "table", "text", "then", "throw", "time", "to", "top", "tran", "transaction", "trigger", "truncate", "try", "union", "unique", "update",
        "using", "values", "varbinary", "varchar", "view", "when", "where", "while", "with",
    };

    private static readonly HashSet<string> SettingsKeywords = new(StringComparer.Ordinal) { "existing", "false", "for", "if", "in", "null", "true" };

    public static IReadOnlyList<Token> Tokenize(string code, string lang) => lang switch
    {
        "csharp" => CSharpHighlighter.Tokenize(code),
        "ts" or "tsx" or "json" => new Scanner(code).Script(lang == "tsx"),
        "css" => new Scanner(code).Css(),
        "html" or "xml" => new Scanner(code).Markup(razor: false),
        "razor" => new Scanner(code).Markup(razor: true),
        "yaml" => new Scanner(code).Yaml(),
        "hcl" or "bicep" => new Scanner(code).Settings(hash: lang == "hcl"),
        "sql" => new Scanner(code).Sql(),
        "shell" => new Scanner(code).Shell(),
        "ini" => new Scanner(code).Ini(),
        _ => [new Token(TokenKind.Plain, code)],
    };

    /// <summary>The tokens of each line, so a comment or a string over several lines keeps its colour on all of them.</summary>
    public static IReadOnlyList<IReadOnlyList<Token>> TokenizeLines(string code, string lang)
    {
        var lines = new List<IReadOnlyList<Token>>();
        var line = new List<Token>();
        foreach (var t in Tokenize(code, lang))
        {
            var parts = t.Text.Split('\n');
            for (var i = 0; i < parts.Length; i++)
            {
                if (i > 0) { lines.Add(line); line = []; }
                if (parts[i].Length > 0) { line.Add(t with { Text = parts[i] }); }
            }
        }
        lines.Add(line);
        return lines;
    }

    private sealed class Scanner(string code)
    {
        private readonly List<Token> _tokens = [];
        private readonly StringBuilder _plain = new();
        private int _i;

        private char At(int offset = 0) => _i + offset < code.Length ? code[_i + offset] : '\0';
        private bool Starts(string text) => string.CompareOrdinal(code, _i, text, 0, text.Length) == 0;

        private void Flush()
        {
            if (_plain.Length == 0) { return; }
            _tokens.Add(new Token(TokenKind.Plain, _plain.ToString()));
            _plain.Clear();
        }

        /// <summary>Takes the text up to <paramref name="end"/> as one token.</summary>
        private void Take(TokenKind kind, int end)
        {
            end = Math.Min(end, code.Length);
            if (kind == TokenKind.Plain) { _plain.Append(code, _i, end - _i); }
            else { Flush(); _tokens.Add(new Token(kind, code[_i..end])); }
            _i = end;
        }

        private int After(string close, int from)
        {
            var at = from < code.Length ? code.IndexOf(close, from, StringComparison.Ordinal) : -1;
            return at < 0 ? code.Length : at + close.Length;
        }

        private int LineEnd()
        {
            var at = code.IndexOf('\n', _i);
            return at < 0 ? code.Length : at;
        }

        /// <summary>The end of a string opened by the quote at <paramref name="start"/>. Only backticks run over lines.</summary>
        private int StringEnd(int start)
        {
            var quote = code[start];
            for (var j = start + 1; j < code.Length; j++)
            {
                if (code[j] == '\\') { j++; continue; }
                if (code[j] == quote) { return j + 1; }
                if (code[j] == '\n' && quote != '`') { return j; }
            }
            return code.Length;
        }

        private static bool IsWord(char c) => char.IsLetterOrDigit(c) || c is '_' or '$';

        private int WordEnd(int from, bool dashes = false)
        {
            while (from < code.Length && (IsWord(code[from]) || (dashes && code[from] == '-'))) { from++; }
            return from;
        }

        private int NumberEnd()
        {
            var j = _i + 1;
            while (j < code.Length && (char.IsLetterOrDigit(code[j]) || code[j] is '_' or '%' || (code[j] == '.' && j + 1 < code.Length && char.IsDigit(code[j + 1])))) { j++; }
            return j;
        }

        public IReadOnlyList<Token> Script(bool jsx)
        {
            while (_i < code.Length)
            {
                var c = At();
                if (Starts("//")) { Take(TokenKind.Comment, LineEnd()); }
                else if (Starts("/*")) { Take(TokenKind.Comment, After("*/", _i + 2)); }
                else if (c is '"' or '`' || (c == '\'' && !InsideWord())) { Take(TokenKind.String, StringEnd(_i)); }
                else if (jsx && c == '<' && (char.IsLetter(At(1)) || (At(1) == '/' && char.IsLetter(At(2)))))
                {
                    Take(TokenKind.Plain, _i + (At(1) == '/' ? 2 : 1));
                    Take(TokenKind.Type, WordEnd(_i, dashes: true));
                }
                else if (char.IsDigit(c)) { Take(TokenKind.Number, NumberEnd()); }
                else if (IsWord(c))
                {
                    var end = WordEnd(_i);
                    var word = code[_i..end];
                    // `x.from` and `{ type: … }` use keywords as names.
                    var name = (_i > 0 && code[_i - 1] == '.') || (end < code.Length && code[end] == ':' && ScriptKeywords.Contains(word) && word is not "default");
                    Take(!name && ScriptKeywords.Contains(word) ? TokenKind.Keyword : char.IsUpper(word[0]) ? TokenKind.Type : TokenKind.Plain, end);
                }
                else { Take(TokenKind.Plain, _i + 1); }
            }
            Flush();
            return _tokens;
        }

        /// <summary>An apostrophe between letters, as in JSX text: "it's".</summary>
        private bool InsideWord() => _i > 0 && char.IsLetter(code[_i - 1]) && char.IsLetter(At(1));

        public IReadOnlyList<Token> Css()
        {
            var depth = 0;
            while (_i < code.Length)
            {
                var c = At();
                if (Starts("/*")) { Take(TokenKind.Comment, After("*/", _i + 2)); }
                else if (c is '"' or '\'') { Take(TokenKind.String, StringEnd(_i)); }
                else if (c == '@') { Take(TokenKind.Preprocessor, WordEnd(_i + 1, dashes: true)); }
                else if (c is '.' or '#' && (char.IsLetter(At(1)) || (c == '#' && char.IsLetterOrDigit(At(1)))))
                {
                    var end = WordEnd(_i + 1, dashes: true);
                    // Inside a rule "#" starts a colour; outside, an id.
                    Take(c == '#' && Declares(_i) ? TokenKind.Number : TokenKind.Type, end);
                }
                else if (char.IsDigit(c)) { Take(TokenKind.Number, NumberEnd()); }
                else if (char.IsLetter(c) || (c == '-' && (char.IsLetter(At(1)) || At(1) == '-')))
                {
                    var end = WordEnd(_i, dashes: true);
                    var next = end;
                    while (next < code.Length && code[next] == ' ') { next++; }
                    Take(depth > 0 && next < code.Length && code[next] == ':' && !Declares(_i) ? TokenKind.Keyword : TokenKind.Plain, end);
                }
                else
                {
                    if (c == '{') { depth++; }
                    if (c == '}') { depth--; }
                    Take(TokenKind.Plain, _i + 1);
                }
            }
            Flush();
            return _tokens;
        }

        /// <summary>Whether a position in CSS is on the value side of a declaration.</summary>
        private bool Declares(int at)
        {
            for (var j = at - 1; j >= 0; j--)
            {
                if (code[j] is '{' or '}' or ';') { return false; }
                if (code[j] == ':') { return true; }
            }
            return false;
        }

        /// <summary>Names before a colon, texts, comments, and the expressions of a pipeline, also inside a text.</summary>
        public IReadOnlyList<Token> Yaml()
        {
            while (_i < code.Length)
            {
                var c = At();
                if (c == '#' && (_i == 0 || char.IsWhiteSpace(code[_i - 1]))) { Take(TokenKind.Comment, LineEnd()); }
                else if (Starts("${{")) { Take(TokenKind.Type, After("}}", _i)); }
                else if (c == '"' || (c == '\'' && !InsideWord()))
                {
                    var end = StringEnd(_i);
                    while (_i < end)
                    {
                        var at = code.IndexOf("${{", _i, end - _i, StringComparison.Ordinal);
                        if (at == _i) { Take(TokenKind.Type, Math.Min(end, After("}}", _i))); }
                        else { Take(TokenKind.String, at < 0 ? end : at); }
                    }
                }
                else if (char.IsDigit(c)) { Take(TokenKind.Number, WordEnd(_i, dashes: true)); }
                else if (IsWord(c))
                {
                    var end = WordEnd(_i, dashes: true);
                    var key = end < code.Length && code[end] == ':' && (end + 1 == code.Length || char.IsWhiteSpace(code[end + 1]));
                    Take(key || code[_i..end] is "true" or "false" or "null" ? TokenKind.Keyword : TokenKind.Plain, end);
                }
                else { Take(TokenKind.Plain, _i + 1); }
            }
            Flush();
            return _tokens;
        }

        /// <summary>Terraform and Bicep: blocks, texts, comments and decorators.</summary>
        public IReadOnlyList<Token> Settings(bool hash)
        {
            while (_i < code.Length)
            {
                var c = At();
                if (Starts("//") || (hash && c == '#')) { Take(TokenKind.Comment, LineEnd()); }
                else if (Starts("/*")) { Take(TokenKind.Comment, After("*/", _i + 2)); }
                else if (Starts("'''")) { Take(TokenKind.String, After("'''", _i + 3)); }
                else if (c == '"' || (c == '\'' && !InsideWord())) { Take(TokenKind.String, StringEnd(_i)); }
                else if (c == '@' && !hash) { Take(TokenKind.Preprocessor, WordEnd(_i + 1)); }
                else if (char.IsDigit(c)) { Take(TokenKind.Number, NumberEnd()); }
                else if (IsWord(c))
                {
                    var end = WordEnd(_i, dashes: hash);
                    var word = code[_i..end];
                    var named = end < code.Length && code[end] == ':';
                    Take(!named && (SettingsKeywords.Contains(word) || (Openers.Contains(word) && FirstInLine())) ? TokenKind.Keyword : TokenKind.Plain, end);
                }
                else { Take(TokenKind.Plain, _i + 1); }
            }
            Flush();
            return _tokens;
        }

        private bool FirstInLine()
        {
            for (var j = _i - 1; j >= 0 && code[j] != '\n'; j--)
            {
                if (!char.IsWhiteSpace(code[j])) { return false; }
            }
            return true;
        }

        public IReadOnlyList<Token> Sql()
        {
            while (_i < code.Length)
            {
                var c = At();
                if (Starts("--")) { Take(TokenKind.Comment, LineEnd()); }
                else if (Starts("/*")) { Take(TokenKind.Comment, After("*/", _i + 2)); }
                else if (c == '\'')
                {
                    // A quote inside a text is written twice, so it closes one text and opens the next: the same colour.
                    var end = code.IndexOf('\'', _i + 1);
                    Take(TokenKind.String, end < 0 ? code.Length : end + 1);
                }
                else if (c == '[' && char.IsLetter(At(1))) { Take(TokenKind.Plain, After("]", _i)); }
                else if (c is '@' or '$' && IsWord(At(1))) { Take(TokenKind.Preprocessor, WordEnd(_i + 1)); }
                else if (char.IsDigit(c)) { Take(TokenKind.Number, NumberEnd()); }
                else if (IsWord(c))
                {
                    var end = WordEnd(_i);
                    var name = _i > 0 && code[_i - 1] == '.';
                    var call = end < code.Length && code[end] == '(';
                    Take(name ? TokenKind.Plain : SqlKeywords.Contains(code[_i..end]) ? TokenKind.Keyword : call ? TokenKind.Type : TokenKind.Plain, end);
                }
                else { Take(TokenKind.Plain, _i + 1); }
            }
            Flush();
            return _tokens;
        }

        /// <summary>Commands as typed into a terminal: the program, its options, variables and texts.</summary>
        public IReadOnlyList<Token> Shell()
        {
            var command = true;
            while (_i < code.Length)
            {
                var c = At();
                var starts = _i == 0 || char.IsWhiteSpace(code[_i - 1]);
                if (c == '#' && starts) { Take(TokenKind.Comment, LineEnd()); }
                else if (c == '"' || (c == '\'' && !InsideWord())) { Take(TokenKind.String, StringEnd(_i)); command = false; }
                else if (c == '$' && (IsWord(At(1)) || At(1) == '{'))
                {
                    Take(TokenKind.Preprocessor, At(1) == '{' ? After("}", _i) : WordEnd(_i + 1));
                    command = false;
                }
                else if (c == '-' && starts && (char.IsLetter(At(1)) || At(1) == '-')) { Take(TokenKind.Type, WordEnd(_i + 1, dashes: true)); }
                else if (IsWord(c) || c is '.' or '/' or '~')
                {
                    var end = _i;
                    while (end < code.Length && !char.IsWhiteSpace(code[end]) && code[end] is not (';' or '|' or '&' or '"' or '\'' or '$' or '(' or ')')) { end++; }
                    end = Math.Max(end, _i + 1);
                    // NAME=value before the program sets a variable for it.
                    Take(command ? TokenKind.Keyword : TokenKind.Plain, end);
                    command = command && code[..end].EndsWith('=');
                }
                else
                {
                    if (c is '|' or '&' or ';' or '(' || (c == '\n' && !(_i > 0 && code[_i - 1] == '\\'))) { command = true; }
                    Take(TokenKind.Plain, _i + 1);
                }
            }
            Flush();
            return _tokens;
        }

        /// <summary>Settings by section, such as the unit files of systemd: [Section], Name=value.</summary>
        public IReadOnlyList<Token> Ini()
        {
            while (_i < code.Length)
            {
                var c = At();
                if (c is '#' or ';' && FirstInLine()) { Take(TokenKind.Comment, LineEnd()); }
                else if (c == '[' && FirstInLine()) { Take(TokenKind.Type, Math.Min(After("]", _i), LineEnd())); }
                else if (IsWord(c) && FirstInLine())
                {
                    var end = _i;
                    while (end < code.Length && code[end] is not ('=' or '\n')) { end++; }
                    Take(end < code.Length && code[end] == '=' ? TokenKind.Keyword : TokenKind.Plain, end);
                }
                else { Take(TokenKind.Plain, _i + 1); }
            }
            Flush();
            return _tokens;
        }

        public IReadOnlyList<Token> Markup(bool razor)
        {
            while (_i < code.Length)
            {
                var c = At();
                if (Starts("<!--")) { Take(TokenKind.Comment, After("-->", _i + 4)); }
                else if (Starts("<?")) { Take(TokenKind.Preprocessor, After("?>", _i + 2)); }
                else if (razor && Starts("@*")) { Take(TokenKind.Comment, After("*@", _i + 2)); }
                else if (razor && Starts("@code"))
                {
                    Take(TokenKind.Preprocessor, _i + 5);
                    Flush();
                    _tokens.AddRange(CSharpHighlighter.Tokenize(code[_i..]));
                    _i = code.Length;
                }
                else if (razor && c == '@' && char.IsLetter(At(1))) { Take(TokenKind.Preprocessor, WordEnd(_i + 1)); }
                else if (c == '<' && (char.IsLetter(At(1)) || At(1) is '/' or '!')) { Tag(razor); }
                else { Take(TokenKind.Plain, _i + 1); }
            }
            Flush();
            return _tokens;
        }

        private void Tag(bool razor)
        {
            Take(TokenKind.Plain, _i + (At(1) is '/' or '!' ? 2 : 1));
            Take(TokenKind.Keyword, NameEnd(_i));
            while (_i < code.Length && At() != '>')
            {
                var c = At();
                if (c is '"' or '\'') { Take(TokenKind.String, StringEnd(_i)); }
                else if (razor && c == '@') { Take(TokenKind.Preprocessor, WordEnd(_i + 1)); }
                else if (char.IsLetter(c)) { Take(TokenKind.Type, NameEnd(_i)); }
                else { Take(TokenKind.Plain, _i + 1); }
            }
            if (_i < code.Length) { Take(TokenKind.Plain, _i + 1); }
        }

        /// <summary>The end of a name in a tag, which may carry a prefix: soap:Envelope, xmlns:xsi.</summary>
        private int NameEnd(int from)
        {
            var end = WordEnd(from, dashes: true);
            return end < code.Length - 1 && code[end] == ':' && char.IsLetter(code[end + 1]) ? WordEnd(end + 1, dashes: true) : end;
        }
    }
}
