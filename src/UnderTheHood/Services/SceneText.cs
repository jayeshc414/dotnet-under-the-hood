using System.Globalization;

namespace UnderTheHood.Services;

/// <summary>One line of the code strip: its text, how many letters it is indented, and where a comment starts in it.</summary>
public readonly record struct CodeLine(string Text, int Indent, int NoteFrom)
{
    public string Code => Text[..NoteFrom];
    public string Note => Text[NoteFrom..];
}

/// <summary>
/// The dark strip of code above a scene. Long code goes on several lines, broken where a reader would break it, so its
/// letters never have to be squeezed to fit.
/// </summary>
public static class CodeStrip
{
    public const double Top = 14, Side = 14, LineH = 24;
    private const double OneLine = 46;

    public static double FontSize(bool tall) => tall ? 17 : 19;
    public static double X(bool tall) => tall ? 12 : 24;
    public static double Width(bool tall) => (tall ? StructLayout.TallW : StructLayout.WideW) - 2 * X(tall);

    /// <summary>The width of one letter: the code font is 0.6 em wide.</summary>
    public static double Letter(bool tall) => FontSize(tall) * 0.6;

    public static int MaxLetters(bool tall) => (int)((Width(tall) - 2 * Side) / Letter(tall));

    public static double Height(int lines) => OneLine + (Math.Max(1, lines) - 1) * LineH;

    /// <summary>How far the scene below moves down to make room for the lines after the first.</summary>
    public static double Extra(string code, bool tall) => code.Length == 0 ? 0 : Height(Lines(code, MaxLetters(tall)).Count) - OneLine;

    /// <summary>Breaks the code into as few lines as possible, at the best places among all ways to do it.</summary>
    public static IReadOnlyList<CodeLine> Lines(string code, int max)
    {
        if (code.Length <= max) return [new CodeLine(code, 0, NoteFrom(code, 0, code.Length))];

        // best[i] is the cheapest way to break the first i letters; from[i] is where its last line starts.
        var best = new double[code.Length + 1];
        var from = new int[code.Length + 1];
        Array.Fill(best, double.MaxValue);
        best[0] = 0;
        for (var end = 1; end <= code.Length; end++)
        {
            var price = end == code.Length ? 0 : Price(code, end);
            if (price < 0) continue;
            for (var start = end - 1; start >= 0; start--)
            {
                if (best[start] == double.MaxValue) continue;
                var length = code[start..end].TrimEnd().Length + Indent(code, start);
                if (length > max) { if (end - start > max + 12) break; continue; }
                // A line that ends early looks odd, unless a statement ends there.
                var empty = price < 2 ? 0 : (double)(max - length) / max;
                var cost = best[start] + 14 + price + (end == code.Length ? (length < 8 ? 3 : 0) : 4 * empty * empty);
                if (cost < best[end]) { best[end] = cost; from[end] = start; }
            }
        }

        var lines = new List<CodeLine>();
        for (var end = code.Length; end > 0; end = from[end])
        {
            var text = code[from[end]..end].TrimEnd();
            lines.Add(new CodeLine(text, Indent(code, from[end]), NoteFrom(code, from[end], from[end] + text.Length)));
        }
        lines.Reverse();
        return lines;
    }

    /// <summary>Breaks a short text in two at the best place near its middle, or gives it back whole when it has none.</summary>
    public static IReadOnlyList<string> Halves(string text)
    {
        var (best, at) = (double.MaxValue, 0);
        for (var i = 4; i <= text.Length - 4; i++)
        {
            var price = Price(text, i);
            if (price is < 0 or >= 12) continue;
            var inside = text.Take(i).Sum(c => c switch { '(' or '[' or '{' => 1, ')' or ']' or '}' => -1, _ => 0 });
            var cost = Math.Max(text[..i].TrimEnd().Length, text.Length - i) + 0.7 * price + 2.5 * Math.Max(0, inside);
            if (cost < best) { (best, at) = (cost, i); }
        }
        return at == 0 ? [text] : [text[..at].TrimEnd(), text[at..]];
    }

    // Statements are separated by three or more spaces: each starts at the margin, and what goes on is indented.
    private static bool NewStatement(string code, int at) => at >= 3 && code.AsSpan(at - 3, 3).IsWhiteSpace();
    private static int Indent(string code, int start) => start == 0 || NewStatement(code, start) ? 0 : 2;

    private static readonly string[] Notes = ["// ", "# ", "-- "];

    private static readonly string[] Clauses =
        ["FROM ", "WHERE ", "GROUP BY", "ORDER BY", "HAVING ", "JOIN ", "INNER ", "LEFT ", "ON ", "AND ", "OR ", "SET ", "VALUES", "INTO ", "UNION", "SELECT ", "OVER ", "INCLUDE ", "WITH "];

    /// <summary>What it costs to start a new line at a position: less where the code pauses, negative where it can't break.</summary>
    private static double Price(string code, int at)
    {
        if (code[at] == ' ') return -1;
        var rest = code.AsSpan(at);
        double price;
        if (code[at - 1] == ' ')
        {
            var before = code.AsSpan(0, at).TrimEnd();
            var last = before.Length == 0 ? ' ' : before[^1];
            price = Starts(rest, Notes) ? 1.5
                : NewStatement(code, at) || last == ';' ? 0
                : Array.Exists(Clauses, c => code.AsSpan(at).StartsWith(c, StringComparison.Ordinal)) ? 1
                : last == ',' || before.EndsWith("=>") || Starts(rest, "&& ", "|| ", "| ", "→ ", "? ", ": ") ? 2
                : last is '{' or '(' or '=' or ':' ? 3
                : 4;
            // An option and its value, or a keyword and what it applies to, belong together.
            if (price >= 2 && GluesOn(before[(before.LastIndexOf(' ') + 1)..], rest)) { price += 5; }
        }
        else if (code[at] == '.' && at + 1 < code.Length && char.IsUpper(code[at + 1]))
        {
            price = code[at - 1] == ')' ? 1 : 5;
        }
        else if (code[at - 1] is '(' or '/' or ',' or '?' or '&') { price = 6; }
        else { price = code[at - 1] is '_' or '.' ? 12 : 60; }

        // Rather not inside a string, a generic argument list or deep inside brackets.
        var quotes = 0;
        var depth = 0;
        var angle = 0;
        for (var i = 0; i < at; i++)
        {
            switch (code[i])
            {
                case '"': quotes++; break;
                case '(' or '[' or '{': depth++; break;
                case ')' or ']' or '}': depth--; break;
                case '<' when i + 1 < code.Length && char.IsLetter(code[i + 1]): angle++; break;
                case '>' when angle > 0 && code[i - 1] != '=' && code[i - 1] != '-': angle--; break;
            }
        }
        // A comment stays in one piece when it can, and the parts of a for loop's head are not statements.
        if (price >= 2 && NoteFrom(code, at - 1, at) == 0) { price += 3; }
        if (depth > 0 && price == 0 && code[at - 1] == ' ' && !NewStatement(code, at)) { price = 4; }
        return price + (quotes % 2 == 1 ? 12 : 0) + (angle > 0 ? 3 : 0) + Math.Clamp(depth, 0, 3) * 0.6;
    }

    private static bool GluesOn(ReadOnlySpan<char> word, ReadOnlySpan<char> next) =>
        (word.Length > 1 && word[0] == '-' && next[0] != '-') ||
        word is "new" or "throw" or "await" or "return" or "var" or "in" or "is" or "async" or "static" or "public" or "a" or "the";

    private static bool Starts(ReadOnlySpan<char> text, params string[] any)
    {
        foreach (var a in any) { if (text.StartsWith(a, StringComparison.Ordinal)) return true; }
        return false;
    }

    /// <summary>
    /// Where the comment in a line starts (or the line's end). A comment starts at "//", "#" or "--" after a space, outside
    /// a string, and runs on over the lines that follow, up to the next statement.
    /// </summary>
    private static int NoteFrom(string code, int start, int end)
    {
        var quoted = false;
        var note = false;
        for (var i = 0; i < end; i++)
        {
            if (code[i] == '"' && !note) { quoted = !quoted; }
            if (note && NewStatement(code, i) && code[i] != ' ') { note = false; }
            if (!note && !quoted && (i == 0 || code[i - 1] == ' ') && Starts(code.AsSpan(i), Notes)) { note = true; }
            if (note && i >= start) return i - start;
        }
        return end - start;
    }
}

/// <summary>How a text is drawn in the room it has: as it is, or a little smaller and only then narrower.</summary>
public readonly record struct TextFit(string? Length, string? Style)
{
    /// <summary>Letters get smaller down to this share of their size before they are squeezed.</summary>
    public const double Smallest = 0.86;

    /// <param name="need">The width the text takes at its own size.</param>
    /// <param name="room">The width there is.</param>
    /// <param name="size">The font size in the style sheet.</param>
    public static TextFit In(double need, double room, double size)
    {
        if (need <= room) return default;
        room = Math.Max(16, room);
        var scale = Math.Max(Smallest, room / need);
        return new TextFit(DiagramEngine.F(room), string.Create(CultureInfo.InvariantCulture, $"font-size: {size * scale:0.##}px"));
    }

    /// <summary>
    /// Splits a row between two texts. Each gets what it needs; when the row is too narrow for both, both give way alike,
    /// which keeps the more squeezed of the two as readable as it can be.
    /// </summary>
    public static (double First, double Second) Share(double first, double second, double room)
    {
        if (first + second <= room || first + second <= 0) return (first, second);
        var scale = room / (first + second);
        return (first * scale, second * scale);
    }

    /// <summary>The width of a text in the monospaced font (0.6 em a letter).</summary>
    public static double Mono(string text, double size) => text.Length * size * 0.6;

    /// <summary>The width of a text in the site's sans font, rather a little too wide than too narrow; bold column names run wider.</summary>
    public static double Sans(string text, double size, double wide = 1.02) => SimText.Ems(text) * size * wide;
}
