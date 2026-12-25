using UnderTheHood.Services;

namespace UnderTheHood.Tests;

public class InlineTextTests
{
    [Fact]
    public void Parses_bold_italic_and_code()
    {
        var spans = InlineText.Parse("A **bold** and *soft* `code` end");
        Assert.Equal(
        [
            new TextSpan(SpanKind.Text, "A "),
            new TextSpan(SpanKind.Bold, "bold"),
            new TextSpan(SpanKind.Text, " and "),
            new TextSpan(SpanKind.Italic, "soft"),
            new TextSpan(SpanKind.Text, " "),
            new TextSpan(SpanKind.Code, "code"),
            new TextSpan(SpanKind.Text, " end"),
        ], spans);
    }

    [Fact]
    public void Stars_inside_code_are_left_alone() =>
        Assert.Equal([new TextSpan(SpanKind.Code, "a * b ** c")], InlineText.Parse("`a * b ** c`"));

    [Theory]
    [InlineData("**all of `x * y`, now** and more", "all of `x * y`, now")]
    [InlineData("**`SELECT **`**", "`SELECT **`")]
    [InlineData("**one *two* three**", "one *two* three")]
    public void Bold_ends_at_its_own_mark(string text, string bold)
    {
        var span = InlineText.Parse(text)[0];
        Assert.Equal(new TextSpan(SpanKind.Bold, bold), span);
        Assert.True(span.HasMarks);
    }

    [Fact]
    public void Italic_ends_at_its_own_mark() =>
        Assert.Equal([new TextSpan(SpanKind.Italic, "a **b** c"), new TextSpan(SpanKind.Text, " d")], InlineText.Parse("*a **b** c* d"));

    [Theory]
    [InlineData("2 * 3 = 6")]
    [InlineData("unclosed **bold")]
    [InlineData("a lone ` tick")]
    public void Unmatched_marks_stay_as_text(string text) =>
        Assert.Equal([new TextSpan(SpanKind.Text, text)], InlineText.Parse(text));

    [Fact]
    public void A_paragraph_of_dashes_is_a_list()
    {
        Assert.Equal(["One.", "`Two`"], InlineText.ListItems("- One.\n- `Two`"));
        Assert.Empty(InlineText.ListItems("- One.\nand more"));
        Assert.Empty(InlineText.ListItems("One - two"));
    }

    [Fact]
    public void Paragraphs_split_on_blank_lines() =>
        Assert.Equal(["One.", "Two\nlines.", "Three."], InlineText.Paragraphs("One.\n\nTwo\nlines.\r\n\r\nThree.\n\n"));

    [Fact]
    public void Plain_strips_marks() =>
        Assert.Equal("Use List<int> now", InlineText.Plain("Use `List<int>` **now**"));

    [Fact]
    public void Plain_strips_marks_inside_marks() =>
        Assert.Equal("Only IQueryable<T> and a * b count.", InlineText.Plain("Only **`IQueryable<T>` *and* `a * b`** count."));

    [Fact]
    public void Empty_input() 
    {
        Assert.Empty(InlineText.Parse(null));
        Assert.Empty(InlineText.Paragraphs("  "));
    }
}
