using System.Diagnostics;
using System.Globalization;
using System.IO.Compression;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.RegularExpressions;

/// <summary>"It doesn't work, see photo." From a week of lines to one request, and what leaves the customer's house on the way.</summary>
static partial class Bundle
{
    static readonly string Folder = Path.Combine(Path.GetTempPath(), "uth-afar"); static readonly JsonSerializerOptions Json = new() { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };
    record Entry(DateTime At, string Level, string Text, string Trace, JsonElement All) { public string? this[string name] => All.TryGetProperty(name, out var v) ? v.ToString() : null; }
    static Entry Read(string line) { var e = JsonDocument.Parse(line).RootElement; return new(e.GetProperty("t").GetDateTime().ToUniversalTime(), e.GetProperty("l").GetString()!, e.GetProperty("m").GetString()!, e.GetProperty("trace").GetString()!, e); }

    public static Task Run()
    {
        if (Directory.Exists(Folder)) { Directory.Delete(Folder, true); }
        Directory.CreateDirectory(Folder); var file = Logs.Make(Folder); var lines = File.ReadAllLines(file); var all = lines.Select(Read).ToArray(); Console.WriteLine($"a week in the log: {all.Length:N0} lines, {new FileInfo(file).Length / 1048576.0:N0} MB");

        Console.WriteLine("\nfrom the photo to the request"); var today = all.Where(e => e.At >= Logs.End.Date).ToArray(); var about = today.Where(e => e.At >= Logs.End.AddMinutes(-20)).ToArray(); var errors = about.Where(e => e.Level == "Error" && e.Text != "Request finished").ToArray();
        Console.WriteLine($"   \"today\"                               {today.Length,8:N0} lines"); Console.WriteLine($"   \"around ten past ten\" (10:00-10:20)    {about.Length,8:N0} lines, of {about.Select(e => e.Trace).Distinct().Count():N0} requests");
        Console.WriteLine($"   ... and an error                       {errors.Length,8:N0} errors of {errors.Select(e => e.Text).Distinct().Count()} kinds"); Console.WriteLine($"   ... and the buyer's address            {about.Count(e => about.Any(x => x.Trace == e.Trace && x["user"] == Logs.TheUser)),8:N0} lines, of {about.Where(e => e["user"] == Logs.TheUser).Select(e => e.Trace).Distinct().Count()} requests");
        var w = Stopwatch.StartNew(); var one = all.Where(e => e.Trace == Logs.TheTrace).ToArray(); Console.WriteLine($"   the number from the screen             {one.Length,8:N0} lines, of 1 request:"); foreach (var e in one) { Console.WriteLine($"      {e.At:HH:mm:ss.fff}  {e.Level,-11}  {e.Text}{(e["article"] is { } a ? $" {a}" : "")}"); }

        Console.WriteLine("\nthree ways to pack it"); var raw = string.Join('\n', lines); var day = string.Join('\n', lines.Skip(all.Length - today.Length));
        Check("everything, as it is", raw); Check("only today, as it is", day); Check("only today, five patterns", Patterns(day)); var key = RandomNumberGenerator.GetBytes(32); w.Restart(); var known = string.Join('\n', today.Select(e => Known(e, key))); Check($"only today, only what's known ({w.ElapsedMilliseconds} ms)", known);
        Console.WriteLine("\na line before and after"); Console.WriteLine("   " + lines[Array.FindIndex(all, e => e.Trace == Logs.TheTrace && e.Text == "Order received")]); Console.WriteLine("   " + Known(all.First(e => e.Trace == Logs.TheTrace && e.Text == "Order received"), key)); Console.WriteLine("   " + Patterns(lines[Array.FindIndex(all, e => e["error"]?.Contains("Password") == true)]).Replace("\\n", " ")[..230]);
        Write(known, today.Length); return Task.CompletedTask;
    }

    static void Check(string name, string text)
    {
        var zip = new MemoryStream(); using (var z = new ZipArchive(zip, ZipArchiveMode.Create, true)) { using var w = new StreamWriter(z.CreateEntry("log.json").Open()); w.Write(text); }
        var still = Logs.Planted.Where(p => text.Contains(p.Text, StringComparison.OrdinalIgnoreCase)).Select(p => p.Kind).ToArray(); var answers = Questions(text.Split('\n').Select(Read).ToArray());
        Console.WriteLine($"   {name,-46} {text.Length / 1048576.0,6:N1} MB, zipped {zip.Length / 1048576.0,5:N1} MB   {still.Length,2} of {Logs.Planted.Length} secrets   {answers.Count(a => a.Right)} of {answers.Length} questions"); if (still.Length is > 0 and < 14) { Console.WriteLine($"      still in it: {string.Join("; ", still)}"); }
        foreach (var a in answers.Where(a => !a.Right)) { Console.WriteLine($"      not answered: {a.Question} ({a.Answer})"); }
    }

    /// <summary>What you'd like to know at home. Each one is really worked out from what has arrived.</summary>
    static (string Question, string Answer, bool Right)[] Questions(Entry[] log)
    {
        var mine = log.Where(e => e.Trace == Logs.TheTrace).ToArray(); var same = log.Where(e => e["error"]?.Contains("Invoice.Total") == true).ToArray(); var traces = same.Select(e => e.Trace).ToHashSet();
        var buyers = log.Where(e => traces.Contains(e.Trace) && e.Text == "Request started").Select(e => e["user"]).Distinct().Count(); var who = mine.FirstOrDefault(e => e["user"] is not null)?["user"]; var hour = log.Where(e => e["user"] == who && e.At > Logs.End.AddHours(-3) && e.Text == "Request started").Select(e => e.Trace).Distinct().Count();
        return [("which request?", $"{mine.Length} lines", mine.Length == 8), ("which error, which line?", mine.FirstOrDefault(e => e["error"] is not null)?["error"] ?? "", mine.Any(e => e["error"]?.Contains("Invoice.cs:line 21") == true)), ("which article?", mine.FirstOrDefault(e => e.Text == "No price")?["article"] ?? "", mine.Any(e => e["article"] == "K-48077")),
            ("since when, how often?", $"{same.Length} times, first {same.FirstOrDefault()?.At:HH:mm}", same.Length == 7), ("how many buyers?", $"{buyers}", buyers == 5), ("what did this buyer do before?", $"{hour} requests", hour is > 0 and < 20)];
    }

    /// <summary>What somebody writes on an afternoon: five patterns for what must not get out.</summary>
    static string Patterns(string text)
    {
        text = Regex.Replace(text, @"[\w.+-]+@[\w-]+\.[\w.-]+", "[e-mail]"); text = Regex.Replace(text, @"Password=[^;]+", "Password=***"); text = Regex.Replace(text, @"Bearer [\w.-]+", "Bearer ***");
        text = Regex.Replace(text, @"\b[A-Z]{2}\d{2}[A-Z0-9]{11,30}\b", "[iban]"); return Regex.Replace(text, @"(\+|\b0)\d[\d /-]{6,}\d", "[phone]");
    }

    static readonly HashSet<string> Harmless = ["t", "l", "m", "trace", "method", "status", "ms", "lines", "article", "price", "order", "importedAt"];
    /// <summary>The other way round: only what's on the list goes out. People get a code that's always the same, and the key for it stays in the house.</summary>
    static string Known(Entry e, byte[] key) => JsonSerializer.Serialize(e.All.EnumerateObject().ToDictionary(p => p.Name, object? (p) => p.Name switch
    {
        _ when Harmless.Contains(p.Name) => p.Value, "path" => p.Value.GetString()!.Split('?')[0], "user" => "buyer-" + Convert.ToHexStringLower(HMACSHA256.HashData(key, Encoding.UTF8.GetBytes(p.Value.GetString()!)))[..6],
        "error" => Error(p.Value.GetString()!), _ => $"[{p.Value.ToString().Length} characters]",
    }), Json);
    static string Error(string text) { var lines = text.Split('\n'); var type = lines[0].Split(':')[0]; return string.Join('\n', lines.Skip(1).Where(l => Frame().IsMatch(l)).Prepend(type.StartsWith("System.InvalidOperation") || type.StartsWith("System.Threading") ? lines[0] : $"{type}: [{lines[0].Length - type.Length - 2} characters]")); }
    [GeneratedRegex(@"^   at [\w.<>`\[\], ()]+( in \w+\.cs:line \d+)?$")] private static partial Regex Frame();

    /// <summary>The file for the customer: only text, so that they can read it before they send it.</summary>
    static void Write(string log, int lines)
    {
        var parts = new Dictionary<string, string>
        {
            ["log.json"] = log, ["machine.txt"] = $"{RuntimeInformation.OSDescription}\n{RuntimeInformation.FrameworkDescription} {RuntimeInformation.RuntimeIdentifier}\n{Environment.ProcessorCount} cores, {GC.GetGCMemoryInfo().TotalAvailableMemoryBytes / 1048576:N0} MB\nculture {CultureInfo.InstalledUICulture.Name}, time zone {TimeZoneInfo.Local.Id}\n",
            ["numbers.txt"] = string.Join('\n', log.Split('\n').Select(Read).Where(e => e.Text == "Request finished").GroupBy(e => e.At.Hour).Select(g => $"{g.Key:00}:00  {g.Count(),6} requests  {g.Count(e => e["status"] is "500" or "502"),4} errors  slowest 5%: {g.Select(e => int.Parse(e["ms"]!, CultureInfo.InvariantCulture)).Order().ElementAt(g.Count() * 95 / 100)} ms")),
        };
        parts["manifest.txt"] = $"portal support, {DateTime.UtcNow:yyyy-MM-dd HH:mm}Z\n{string.Join('\n', parts.Select(p => $"{Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(p.Value)))[..16]}  {p.Value.Length,10:N0}  {p.Key}"))}\nmasked: {Regex.Count(log, @"\[\d+ characters\]"):N0} texts, {Regex.Count(log, "\"buyer-"):N0} names of buyers\n";
        var file = Path.Combine(Folder, "support.zip"); using (var zip = ZipFile.Open(file, ZipArchiveMode.Create)) { foreach (var (name, text) in parts) { using var w = new StreamWriter(zip.CreateEntry(name, CompressionLevel.SmallestSize).Open()); w.Write(text); } }
        Console.WriteLine($"\nsupport.zip: {new FileInfo(file).Length / 1024:N0} KB, {lines:N0} lines"); Console.WriteLine(parts["manifest.txt"]); Console.WriteLine(parts["numbers.txt"]);
    }
}
