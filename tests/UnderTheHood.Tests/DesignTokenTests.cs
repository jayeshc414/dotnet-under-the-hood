using System.Globalization;
using System.Text.RegularExpressions;

namespace UnderTheHood.Tests;

/// <summary>Checks for milestone D1: one token file, no stray colours, readable text, self-hosted fonts.</summary>
public partial class DesignTokenTests
{
    private static string Css(string name) => File.ReadAllText(Path.Combine(TestContent.WwwRoot, "css", name));

    [GeneratedRegex(@"#[0-9a-fA-F]{3,8}\b")]
    private static partial Regex HexColour();

    [Fact]
    public void Tokens_load_before_every_other_stylesheet()
    {
        var html = File.ReadAllText(Path.Combine(TestContent.WwwRoot, "index.html"));
        var sheets = Regex.Matches(html, "<link rel=\"stylesheet\" href=\"([^\"]+)\"").Select(m => m.Groups[1].Value).ToList();
        Assert.Equal("css/tokens.css", sheets[0]);
    }

    [Fact]
    public void No_hex_colours_outside_the_token_file()
    {
        var src = Path.GetDirectoryName(TestContent.WwwRoot)!;
        var files = Directory.EnumerateFiles(src, "*.*", SearchOption.AllDirectories)
            .Where(f => f.EndsWith(".css") || f.EndsWith(".razor") || f.EndsWith(".razor.css") || f.EndsWith(".js"))
            .Where(f => !f.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}")
                        && !f.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}")
                        && !f.EndsWith("tokens.css"));
        var offenders = files
            .SelectMany(f => File.ReadAllLines(f).Select((line, i) => (f, i, line)))
            .Where(x => HexColour().IsMatch(x.line))
            .Select(x => $"{Path.GetFileName(x.f)}:{x.i + 1}: {x.line.Trim()}")
            .ToList();
        Assert.Empty(offenders);
    }

    [Theory]
    [InlineData(":root", "--ink-body", "--surface")]
    [InlineData(":root", "--ink-muted", "--surface")]
    [InlineData(":root", "--ink-subtle", "--surface")]
    [InlineData(":root", "--ink", "--go")]
    [InlineData(":root", "--link", "--page")]
    [InlineData(":root", "--ink-subtle", "--page")]
    [InlineData(":root", "--ink-subtle", "--code-bg")]
    [InlineData(":root", "--warn-ink", "--page")]
    [InlineData(":root", "--warn-ink", "--meta")]
    [InlineData(":root", "--risk-ink", "--surface")]
    [InlineData(":root", "--code-num", "--code-bg")]
    [InlineData(":root", "--code-com", "--code-bg")]
    [InlineData("[data-theme=\"dark\"]", "--ink-body", "--surface")]
    [InlineData("[data-theme=\"dark\"]", "--ink-muted", "--surface")]
    [InlineData("[data-theme=\"dark\"]", "--ink-subtle", "--surface")]
    [InlineData("[data-theme=\"dark\"]", "--ink", "--go")]
    [InlineData("[data-theme=\"dark\"]", "--link", "--page")]
    [InlineData("[data-theme=\"dark\"]", "--ink-subtle", "--page")]
    [InlineData("[data-theme=\"dark\"]", "--warn-ink", "--page")]
    [InlineData("[data-theme=\"dark\"]", "--risk-ink", "--surface")]
    [InlineData("[data-theme=\"dark\"]", "--code-com", "--code-bg")]
    public void Text_tokens_reach_4_5_to_1_contrast(string block, string fg, string bg)
    {
        var tokens = ReadBlock(block);
        var ratio = Contrast(tokens[fg], tokens[bg]);
        Assert.True(ratio >= 4.5, $"{block} {fg} on {bg}: {ratio:0.00}:1");
    }

    [Fact]
    public void Fonts_are_self_hosted_with_their_licences()
    {
        var fonts = Path.Combine(TestContent.WwwRoot, "fonts");
        foreach (var file in new[]
                 {
                     "inter-latin-400-normal.woff2", "inter-latin-500-normal.woff2", "inter-latin-600-normal.woff2",
                     "inter-latin-700-normal.woff2", "source-serif-4-latin-700-normal.woff2",
                     "jetbrains-mono-latin-400-normal.woff2", "jetbrains-mono-latin-700-normal.woff2",
                     "OFL-Inter.txt", "OFL-SourceSerif4.txt", "OFL-JetBrainsMono.txt",
                 })
        {
            Assert.True(File.Exists(Path.Combine(fonts, file)), file);
        }

        var tokens = Css("tokens.css");
        Assert.DoesNotContain("http", tokens);
        Assert.Equal(7, Regex.Matches(tokens, "font-display: swap").Count);
    }

    /// <summary>Reads the hex colour tokens of the first block whose selector is exactly <paramref name="selector"/>.</summary>
    private static Dictionary<string, string> ReadBlock(string selector)
    {
        var css = Css("tokens.css");
        var start = css.IndexOf(selector + " {", StringComparison.Ordinal);
        Assert.True(start >= 0, selector);
        var body = css[start..css.IndexOf('}', start)];
        return Regex.Matches(body, @"(--[\w-]+):\s*(#[0-9a-fA-F]{6})")
            .ToDictionary(m => m.Groups[1].Value, m => m.Groups[2].Value);
    }

    private static double Contrast(string a, string b)
    {
        var (la, lb) = (Luminance(a), Luminance(b));
        return (Math.Max(la, lb) + 0.05) / (Math.Min(la, lb) + 0.05);
    }

    private static double Luminance(string hex)
    {
        double Channel(int i)
        {
            var c = int.Parse(hex.AsSpan(1 + i * 2, 2), NumberStyles.HexNumber) / 255.0;
            return c <= 0.03928 ? c / 12.92 : Math.Pow((c + 0.055) / 1.055, 2.4);
        }
        return 0.2126 * Channel(0) + 0.7152 * Channel(1) + 0.0722 * Channel(2);
    }
}
