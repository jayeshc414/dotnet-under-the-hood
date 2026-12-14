namespace UnderTheHood.Models;

public sealed record GlossaryTerm
{
    public string Term { get; set; } = "";
    public string Definition { get; set; } = "";
    public List<string> Lessons { get; set; } = [];
}
