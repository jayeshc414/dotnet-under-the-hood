using System.Globalization;
using System.Reflection.Metadata;
using System.Reflection.Metadata.Ecma335;
using System.Reflection.PortableExecutable;
using System.Text.RegularExpressions;

/// <summary>From "portal.dll:token 0x6000026+0x1e" to a line of code, with the dll and the pdb that were kept at home. TRACE=file KEPT=folder</summary>
static partial class Lines
{
    public static Task Run()
    {
        var kept = Environment.GetEnvironmentVariable("KEPT")!; var text = File.ReadAllText(Environment.GetEnvironmentVariable("TRACE")!); using var program = new PEReader(File.OpenRead(Path.Combine(kept, "portal.dll"))); var id = program.GetMetadataReader() is var m ? m.GetGuid(m.GetModuleDefinition().Mvid) : default;
        if (Id().Match(text) is { Success: true } there && Guid.Parse(there.Groups[1].Value) != id) { Console.WriteLine($"   these files are from another version: the customer has {there.Groups[1].Value[..8]}, this is {id.ToString()[..8]}"); if (Environment.GetEnvironmentVariable("ANYWAY") is null) { return Task.CompletedTask; } }
        using var provider = MetadataReaderProvider.FromPortablePdbStream(File.OpenRead(Path.Combine(kept, "portal.pdb"))); var pdb = provider.GetMetadataReader();
        foreach (var line in text.Split('\n').Where(l => l.Contains("portal.dll:token"))) { Console.WriteLine(Address().Replace(line, a => Where(pdb, Hex(a.Groups[1].Value), Hex(a.Groups[2].Value)))); }
        return Task.CompletedTask;
    }
    static int Hex(string s) => int.Parse(s, NumberStyles.HexNumber, CultureInfo.InvariantCulture);

    /// <summary>The last visible line that begins at this place in the method, or before it.</summary>
    static string Where(MetadataReader pdb, int token, int offset)
    {
        var points = pdb.GetMethodDebugInformation(MetadataTokens.MethodDefinitionHandle(token & 0xFFFFFF).ToDebugInformationHandle()).GetSequencePoints(); SequencePoint? hit = null;
        foreach (var p in points) { if (p.Offset <= offset && !p.IsHidden) { hit = p; } }
        return hit is { } h ? $"in {Path.GetFileName(pdb.GetString(pdb.GetDocument(h.Document).Name))}:line {h.StartLine}" : "in portal.dll";
    }
    [GeneratedRegex("in portal.dll:token 0x([0-9a-f]+)\\+0x([0-9a-f]+)")] private static partial Regex Address();
    [GeneratedRegex("module ([0-9a-f-]{36})")] private static partial Regex Id();
}
