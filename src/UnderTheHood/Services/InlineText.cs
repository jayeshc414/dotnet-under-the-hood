namespace UnderTheHood.Services;

public enum SpanKind
{
    Text,
    Bold,
    Italic,
    Code,
}

/// <summary>One piece of a text. Bold and italic pieces can carry marks of their own, such as code in bold.</summary>
public readonly record struct TextSpan(SpanKind Kind, string Text)
{
    public bool HasMarks => Kind is SpanKind.Bold or SpanKind.Italic && Text.AsSpan().ContainsAny('`', '*');
}

/// <summary>
/// A tiny formatter for lesson prose: paragraphs split on blank lines, a list when every line starts with "- ",
/// <c>**bold**</c>, <c>*italic*</c> and <c>`code`</c>. Output is rendered as text, never as raw HTML.
/// </summary>
public static class InlineText
{
    public static IReadOnlyList<string> Paragraphs(string? text) =>
        string.IsNullOrWhiteSpace(text)
            ? []
            : text.Replace("\r\n", "\n").Split("\n\n", StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

    /// <summary>The items if the paragraph is a list, otherwise none.</summary>
    public static IReadOnlyList<string> ListItems(string paragraph)
    {
        var lines = paragraph.Split('\n', StringSplitOptions.TrimEntries);
        return lines.All(l => l.StartsWith("- ", StringComparison.Ordinal)) ? [.. lines.Select(l => l[2..])] : [];
    }

    public static IReadOnlyList<TextSpan> Parse(string? text)
    {
        var spans = new List<TextSpan>();
        if (string.IsNullOrEmpty(text))
        {
            return spans;
        }

        var buffer = new System.Text.StringBuilder();
        var i = 0;

        void Flush()
        {
            if (buffer.Length > 0)
            {
                spans.Add(new TextSpan(SpanKind.Text, buffer.ToString()));
                buffer.Clear();
            }
        }

        while (i < text.Length)
        {
            if (text[i] == '`')
            {
                var end = text.IndexOf('`', i + 1);
                if (end > i + 1)
                {
                    Flush();
                    spans.Add(new TextSpan(SpanKind.Code, text[(i + 1)..end]));
                    i = end + 1;
                    continue;
                }
            }
            else if (text[i] == '*' && i + 1 < text.Length && text[i + 1] == '*')
            {
                var end = Closing(text, i + 2, "**");
                if (end > i + 2)
                {
                    Flush();
                    spans.Add(new TextSpan(SpanKind.Bold, text[(i + 2)..end]));
                    i = end + 2;
                    continue;
                }
            }
            else if (text[i] == '*' && i + 1 < text.Length && !char.IsWhiteSpace(text[i + 1]))
            {
                var end = Closing(text, i + 1, "*");
                if (end > i + 1 && !char.IsWhiteSpace(text[end - 1]))
                {
                    Flush();
                    spans.Add(new TextSpan(SpanKind.Italic, text[(i + 1)..end]));
                    i = end + 1;
                    continue;
                }
            }

            buffer.Append(text[i]);
            i++;
        }

        Flush();
        return spans;
    }

    /// <summary>The text without formatting marks, for search, previews and screen readers.</summary>
    public static string Plain(string? text) =>
        string.Concat(Parse(text).Select(s => s.HasMarks ? Plain(s.Text) : s.Text));

    /// <summary>Where the mark closes. A star inside `code` doesn't count, and a single one isn't half of a double one.</summary>
    private static int Closing(string text, int from, string mark)
    {
        for (var i = from; i < text.Length; i++)
        {
            if (text[i] == '`' && text.IndexOf('`', i + 1) is > 0 and var end)
            {
                i = end;
            }
            else if (text[i] == '*')
            {
                var twice = i + 1 < text.Length && text[i + 1] == '*';
                if (twice == (mark.Length == 2))
                {
                    return i;
                }

                i += twice ? 1 : 0;
            }
        }

        return -1;
    }
}
