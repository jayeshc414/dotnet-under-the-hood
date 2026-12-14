using UnderTheHood.Services;

namespace UnderTheHood.Tests;

public class CSharpHighlighterTests
{
    private static List<Token> NonPlain(string code) =>
        CSharpHighlighter.Tokenize(code).Where(t => t.Kind != TokenKind.Plain).ToList();

    [Theory]
    [InlineData("var x = 1;")]
    [InlineData("// only a comment")]
    [InlineData("var s = $\"{a} and \\\"b\\\"\"; /* x */ #if DEBUG")]
    [InlineData("var raw = \"\"\"\n  hi \"there\"\n  \"\"\";")]
    [InlineData("unterminated \"string")]
    [InlineData("")]
    public void Tokens_concatenate_back_to_the_source(string code) =>
        Assert.Equal(code, string.Concat(CSharpHighlighter.Tokenize(code).Select(t => t.Text)));

    [Fact]
    public void Keywords_types_numbers_and_strings()
    {
        var tokens = NonPlain("public static int Add(int a) => a + 42; var s = \"hi\";");
        Assert.Contains(new Token(TokenKind.Keyword, "public"), tokens);
        Assert.Contains(new Token(TokenKind.Keyword, "int"), tokens);
        Assert.Contains(new Token(TokenKind.Type, "Add"), tokens);
        Assert.Contains(new Token(TokenKind.Number, "42"), tokens);
        Assert.Contains(new Token(TokenKind.String, "\"hi\""), tokens);
        Assert.DoesNotContain(tokens, t => t.Text == "a");
    }

    [Fact]
    public void Comments_are_not_split()
    {
        var tokens = NonPlain("x = 1; // a \"quoted\" int\ny = 2;");
        Assert.Contains(new Token(TokenKind.Comment, "// a \"quoted\" int"), tokens);
        Assert.DoesNotContain(tokens, t => t.Kind == TokenKind.String);
    }

    [Fact]
    public void Verbatim_string_with_doubled_quotes()
    {
        var tokens = NonPlain("var p = @\"C:\\dir\\\"\"x\"\"\";");
        Assert.Contains(new Token(TokenKind.String, "@\"C:\\dir\\\"\"x\"\"\""), tokens);
    }

    [Fact]
    public void Interpolated_and_raw_strings()
    {
        Assert.Contains(new Token(TokenKind.String, "$\"n={n}\""), NonPlain("var t = $\"n={n}\";"));
        Assert.Contains(new Token(TokenKind.String, "\"\"\"a \"b\" c\"\"\""), NonPlain("var r = \"\"\"a \"b\" c\"\"\";"));
    }

    [Fact]
    public void Preprocessor_only_at_line_start()
    {
        var tokens = NonPlain("#if NET5_0_OR_GREATER\nx();\n#endif");
        Assert.Contains(new Token(TokenKind.Preprocessor, "#if NET5_0_OR_GREATER"), tokens);
        Assert.Contains(new Token(TokenKind.Preprocessor, "#endif"), tokens);
    }

    [Fact]
    public void Numbers_with_separators_and_decimals()
    {
        var tokens = NonPlain("var a = 1_000; var b = 3.14; var c = 0xFF; var d = x1;");
        Assert.Contains(new Token(TokenKind.Number, "1_000"), tokens);
        Assert.Contains(new Token(TokenKind.Number, "3.14"), tokens);
        Assert.Contains(new Token(TokenKind.Number, "0xFF"), tokens);
        Assert.DoesNotContain(tokens, t => t.Text == "1");
    }

    [Fact]
    public void Char_literals()
    {
        Assert.Contains(new Token(TokenKind.String, "'\\''"), NonPlain("var c = '\\'';"));
    }
}
