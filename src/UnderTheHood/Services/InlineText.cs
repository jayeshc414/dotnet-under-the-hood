namespace UnderTheHood.Services;

public enum SpanKind
{
    Text,
    Bold,
    Italic,
    Code,
}

public readonly record struct TextSpan(SpanKind Kind, string Text);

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
                var end = text.IndexOf("**", i + 2, StringComparison.Ordinal);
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
                var end = text.IndexOf('*', i + 1);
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

    /// <summary>The text without formatting marks, for search and previews.</summary>
    public static string Plain(string? text) =>
        string.Concat(Parse(text).Select(s => s.Text));
}
