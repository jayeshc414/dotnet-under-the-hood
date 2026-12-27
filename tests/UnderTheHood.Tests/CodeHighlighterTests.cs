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
        { "yaml", "on: [push]   # when\njobs:\n  test:\n    timeout-minutes: 15\n    steps:\n      - run: echo \"Hi ${{ github.actor }}\" it's\n        env: { KEY: '${{ secrets.KEY }}' }" },
        { "hcl", "resource \"docker_volume\" \"orders\" {\n  name = \"${var.prefix}-orders\" # one\n  count = 2 // two\n}\n/* three */" },
        { "bicep", "@allowed(['dev', 'prod'])\nparam env string\nvar prod = env == 'prod' // yes\nresource plan 'Microsoft.Web/serverfarms@2024-11-01' existing = { name: 'plan-${env}' }\nvar long = '''\nit's\n'''" },
        { "sql", "select [No], upper(name) from dbo.Orders where city = 'O''Fallon' and total > @min -- one\n/* two */ order by 1;" },
        { "sql", "select 'never closed" },
        { "xml", "<?xml version=\"1.0\"?>\n<soap:Envelope xmlns:soap=\"http://x\">\n  <soap:Body><Price xsi:nil='true' /></soap:Body> <!-- a -->\n</soap:Envelope>" },
        { "shell", "KEY=1 ./doctor --proxy \"$HTTPS_PROXY\" | grep -v ok # one\nsudo systemctl start shop && echo it's ${HOME}/x \\\n  --now" },
        { "ini", "# one\n[Service]\nExecStart=/opt/shop/shop --urls http://*:5000\nRestart=on-failure\n; two\nplain" },
        { "yaml", "a: \"never closed ${{ x" },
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
    [InlineData("sql", "SELECT Name FROM Orders", "SELECT", "Keyword")]
    [InlineData("sql", "select count(*) from orders", "count", "Type")]
    [InlineData("sql", "where o.date = '2026-01-01'", "'2026-01-01'", "String")]
    [InlineData("sql", "where id = @id -- mine", "@id", "Preprocessor")]
    [InlineData("sql", "where id = @id -- mine", "-- mine", "Comment")]
    [InlineData("xml", "<soap:Body>", "soap:Body", "Keyword")]
    [InlineData("xml", "<a xmlns:xsi=\"x\">", "xmlns:xsi", "Type")]
    [InlineData("shell", "cat a | grep -v ok", "grep", "Keyword")]
    [InlineData("shell", "dotnet publish --self-contained", "--self-contained", "Type")]
    [InlineData("shell", "echo $HOME", "$HOME", "Preprocessor")]
    [InlineData("ini", "[Unit]\nAfter=network.target", "[Unit]", "Type")]
    [InlineData("ini", "[Unit]\nAfter=network.target", "After", "Keyword")]
    [InlineData("yaml", "timeout-minutes: 15", "timeout-minutes", "Keyword")]
    [InlineData("yaml", "timeout-minutes: 15", "15", "Number")]
    [InlineData("yaml", "- uses: a/b@v7   # pinned", "# pinned", "Comment")]
    [InlineData("yaml", "run: echo \"Hi ${{ github.actor }}!\"", "${{ github.actor }}", "Type")]
    [InlineData("yaml", "run: echo \"Hi ${{ github.actor }}!\"", "\"Hi ", "String")]
    [InlineData("hcl", "resource \"docker_volume\" \"orders\" { }", "resource", "Keyword")]
    [InlineData("hcl", "  name = \"orders\"  # why", "# why", "Comment")]
    [InlineData("bicep", "param env string", "param", "Keyword")]
    [InlineData("bicep", "@secure()\nparam password string", "@secure", "Preprocessor")]
    [InlineData("bicep", "name: 'app-${name}'", "'app-${name}'", "String")]
    public void Knows_the_parts_of_each_language(string lang, string code, string text, string kind) => Assert.Equal(kind, Kind(code, lang, text));

    [Fact]
    public void A_keyword_used_as_a_name_is_not_a_keyword()
    {
        Assert.DoesNotContain(CodeHighlighter.Tokenize("z.string().from; { type: 1 }", "ts"), t => t.Kind.ToString() == "Keyword");
    }

    [Fact]
    public void A_block_word_only_counts_at_the_start_of_a_line()
    {
        Assert.Contains(CodeHighlighter.Tokenize("  value = data.azurerm_client.id", "hcl"), t => t.Text.Contains("data") && t.Kind == TokenKind.Plain);
        Assert.Contains(CodeHighlighter.Tokenize("  type: 'x'", "bicep"), t => t.Text.Contains("type") && t.Kind == TokenKind.Plain);
    }

    [Fact]
    public void An_apostrophe_in_text_does_not_open_a_string()
    {
        Assert.DoesNotContain(CodeHighlighter.Tokenize("<p>It's here</p>", "tsx"), t => t.Kind.ToString() == "String");
    }
}
