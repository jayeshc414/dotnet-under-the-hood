using UnderTheHood.Services;

namespace UnderTheHood.Tests;

public class CodeHighlighterTests
{
    private static string Kind(string code, string lang, string text) =>
        CodeHighlighter.Tokenize(code, lang).First(t => t.Text == text).Kind.ToString();

    public static TheoryData<string, string> Samples() => new()
    {
        { "ts", "const id: number = 42; // a comment\nconst s = `a ${id} b\nc`;\ntype Order = { type: 'open' | \"closed\" };" },
        { "tsx", "export function Row({ order }: Props) {\n  return <li className=\"row\">It's {order.total}</li>;\n}" },
        { "css", ".card:hover { color: #1a2b3c; margin: 0 auto; } /* note */\n@media (min-width: 600px) { #main { --gap: 1.5rem; } }" },
        { "html", "<!doctype html>\n<button type=\"button\" disabled>Save</button> <!-- a\ncomment -->" },
        { "razor", "@page \"/orders\"\n<p class=\"x\" @onclick=\"Load\">@total</p> @* note *@\n@code {\n    private int total = 1; // one\n}" },
        { "json", "{ \"id\": 12.5, \"ok\": true, \"none\": null }" },
        { "text", "anything 'goes\n  here" },
        { "csharp", "var x = $\"{a:N0}\"; // y" },
        { "ts", "" },
        { "ts", "unfinished 'string\nnext" },
        { "html", "<a href=\"open" },
        { "css", "/* never closed" },
    };

    [Theory]
    [MemberData(nameof(Samples))]
    public void Nothing_is_lost(string lang, string code)
    {
        Assert.Contains(lang, CodeHighlighter.Languages);
        Assert.Equal(code, string.Concat(CodeHighlighter.Tokenize(code, lang).Select(t => t.Text)));
        var lines = CodeHighlighter.TokenizeLines(code, lang);
        Assert.Equal(code.Split('\n').Length, lines.Count);
        Assert.Equal(code, string.Join('\n', lines.Select(l => string.Concat(l.Select(t => t.Text)))));
    }

    [Theory]
    [InlineData("ts", "const a = b.from;", "const", "Keyword")]
    [InlineData("ts", "const a = 0x1F;", "0x1F", "Number")]
    [InlineData("ts", "let o: Order;", "Order", "Type")]
    [InlineData("ts", "x = 'it\\'s'; y", "'it\\'s'", "String")]
    [InlineData("ts", "a /* b */ c", "/* b */", "Comment")]
    [InlineData("tsx", "return <OrderRow key={1} />;", "OrderRow", "Type")]
    [InlineData("css", ".card { color: red }", ".card", "Type")]
    [InlineData("css", ".card { color: red }", "color", "Keyword")]
    [InlineData("css", "a { color: #fff }", "#fff", "Number")]
    [InlineData("css", "@media print { }", "@media", "Preprocessor")]
    [InlineData("html", "<button type=\"button\">", "button", "Keyword")]
    [InlineData("html", "<button type=\"button\">", "type", "Type")]
    [InlineData("razor", "<p>@total</p>", "@total", "Preprocessor")]
    [InlineData("razor", "@code { int x; }", "int", "Keyword")]
    public void Knows_the_parts_of_each_language(string lang, string code, string text, string kind) => Assert.Equal(kind, Kind(code, lang, text));

    [Fact]
    public void A_keyword_used_as_a_name_is_not_a_keyword()
    {
        Assert.DoesNotContain(CodeHighlighter.Tokenize("z.string().from; { type: 1 }", "ts"), t => t.Kind.ToString() == "Keyword");
    }

    [Fact]
    public void An_apostrophe_in_text_does_not_open_a_string()
    {
        Assert.DoesNotContain(CodeHighlighter.Tokenize("<p>It's here</p>", "tsx"), t => t.Kind.ToString() == "String");
    }
}
