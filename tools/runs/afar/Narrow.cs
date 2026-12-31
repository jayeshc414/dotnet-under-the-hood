using System.Diagnostics;
using System.Globalization;

/// <summary>"Here it works, there it doesn't", and 32 settings differ. Each try really starts the program with some of theirs and some of ours.</summary>
static class Narrow
{
    /// <summary>Name, ours, theirs. All of them are real variables; the export only looks at a few of them.</summary>
    static readonly (string Name, string Ours, string Theirs)[] Differences =
    [
        ("TZ", "Europe/Berlin", "UTC"), ("HOME", "/root", "/nonexistent"), ("TMPDIR", "/tmp", "/var/tmp"), ("HTTPS_PROXY", "", "http://proxy.corp.example:3128"), ("NO_PROXY", "", ".corp.example"), ("ASPNETCORE_ENVIRONMENT", "Development", "Production"), ("DOTNET_gcServer", "0", "1"), ("DOTNET_TieredPGO", "1", "0"),
        ("LANG", "en_US.UTF-8", "de_DE.UTF-8"), ("DOTNET_ReadyToRun", "1", "0"), ("DOTNET_TieredCompilation", "1", "0"), ("DOTNET_EnableDiagnostics", "1", "0"), ("DOTNET_SYSTEM_NET_DISABLEIPV6", "0", "1"), ("Prices__Url", "http://localhost:9200", "https://prices.corp.example/v2"), ("Prices__Timeout", "00:00:05", "00:00:30"), ("Prices__PerSecond", "50", "20"),
        ("Mail__Server", "localhost", "mail.corp.example"), ("Mail__From", "test@portal.example", "orders@corp.example"), ("Orders__ApprovalAbove", "", "5000"), ("Orders__Returns", "true", "false"), ("Labels__Printer", "", "10.20.4.71"), ("Labels__Width", "100", "104"), ("Export__Folder", "/tmp", "/srv/export"), ("Export__Separator", ";", ","),
        ("Export__Header", "true", "false"), ("Export__Encoding", "utf-8", "iso-8859-1"), ("Sql__Server", "localhost", "sql07"), ("Sql__Timeout", "15", "30"), ("Logging__LogLevel__Default", "Debug", "Warning"), ("Kestrel__Limits__MaxRequestBodySize", "30000000", "1000000"), ("Uploads__Folder", "/tmp/up", "/srv/up"), ("Backup__At", "", "23:30"),
    ];
    static int tries;

    /// <summary>The program with the fault in it: an export with three columns.</summary>
    public static Task Export()
    {
        var separator = Environment.GetEnvironmentVariable("Export__Separator") ?? ";"; if (Environment.GetEnvironmentVariable("Export__Header") == "true") { Console.WriteLine(string.Join(separator, "article", "pieces", "price")); }
        foreach (var (article, pieces, price) in new[] { ("K-20418", 4, 12.5m), ("K-07311", 10, 3.1m) }) { Console.WriteLine(string.Join(separator, article, pieces, Environment.GetEnvironmentVariable("REPAIRED") is null ? price : price.ToString(CultureInfo.InvariantCulture))); }
        return Task.CompletedTask;
    }

    static bool Broken(IEnumerable<int> theirs)
    {
        tries++; var set = theirs.ToHashSet(); var start = new ProcessStartInfo(Environment.ProcessPath!, "export") { RedirectStandardOutput = true, RedirectStandardError = true };
        for (var i = 0; i < Differences.Length; i++) { var value = set.Contains(i) ? Differences[i].Theirs : Differences[i].Ours; if (value == "") { start.Environment.Remove(Differences[i].Name); } else { start.Environment[Differences[i].Name] = value; } }
        using var p = Process.Start(start)!; var text = p.StandardOutput.ReadToEnd(); p.WaitForExit(); if (p.ExitCode != 0) { throw new InvalidOperationException(p.StandardError.ReadToEnd()); }
        var separator = set.Contains(Array.FindIndex(Differences, d => d.Name == "Export__Separator")) ? ',' : ';'; return text.Split('\n', StringSplitOptions.RemoveEmptyEntries).Any(l => l.Split(separator).Length != 3);
    }

    public static Task Run()
    {
        var all = Enumerable.Range(0, Differences.Length).ToArray(); Console.WriteLine($"{all.Length} differences. All ours: {(Broken([]) ? "broken" : "fine")}. All theirs: {(Broken(all) ? "broken" : "fine")}."); var w = Stopwatch.StartNew();
        tries = 0; var one = all.Where(i => Broken([i])).ToArray(); Console.WriteLine($"ours, and one of theirs each time:   {tries} tries, broken with: {(one.Length == 0 ? "none of them" : string.Join(", ", one.Select(i => Differences[i].Name)))}");
        tries = 0; var back = all.Where(i => !Broken(all.Where(x => x != i))).ToArray(); Console.WriteLine($"theirs, and one of ours each time:   {tries} tries, fine again with: {string.Join(", ", back.Select(i => Differences[i].Name))}");
        tries = 0; var needed = new List<int>(); var rest = all.Length;
        while (true)
        {
            if (Broken(needed)) { Console.WriteLine($"   try {tries,2}: only {string.Join(" and ", needed.Select(i => Differences[i].Name))}: broken. That's all of them."); break; }
            if (needed.Count > 0) { Console.WriteLine($"   try {tries,2}: only {string.Join(" and ", needed.Select(i => Differences[i].Name))}: fine. Something's still missing."); }
            int works = 0, breaks = rest; while (breaks - works > 1) { var half = (works + breaks) / 2; var broken = Broken(needed.Concat(Enumerable.Range(0, half))); Console.WriteLine($"   try {tries,2}: {(needed.Count > 0 ? Differences[needed[0]].Name + " and " : "")}the first {half,2} of theirs: {(broken ? "broken" : "fine")}"); if (broken) { breaks = half; } else { works = half; } }
            needed.Insert(0, breaks - 1); rest = breaks - 1; Console.WriteLine($"            so number {breaks} is one of them: {Differences[breaks - 1].Name}");
        }
        Console.WriteLine($"always the half:                     {tries} tries"); Environment.SetEnvironmentVariable("REPAIRED", "yes"); tries = 0; Console.WriteLine($"repaired in the program: with all of theirs {(Broken(all) ? "broken" : "fine")}, with one of theirs each time broken with {all.Count(i => Broken([i]))}, with one of ours each time broken with {all.Count(i => Broken(all.Where(x => x != i)))}"); Console.WriteLine($"({w.Elapsed.TotalSeconds:N0} s in all)"); return Task.CompletedTask;
    }
}
