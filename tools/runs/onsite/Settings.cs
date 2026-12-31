using System.ComponentModel.DataAnnotations;
using Microsoft.Data.SqlClient;
using Microsoft.Extensions.Options;

/// <summary>Our settings, their settings, and where a wrong one goes unnoticed.</summary>
static class Settings
{
    public sealed class Prices
    {
        [Required, Url] public string? Url { get; set; }
        [Range(1, 1000)] public int PerSecond { get; set; } = 50;
        public TimeSpan Timeout { get; set; } = TimeSpan.FromSeconds(30);
        public string? Proxy { get; set; }
        public string[] Alarm { get; set; } = [];
    }

    /// <summary>The same, but it doesn't believe everything.</summary>
    public sealed class Careful
    {
        [Required, Url] public string? Url { get; set; }
        [Range(1, 1000)] public int PerSecond { get; set; } = 50;
        [Range(typeof(TimeSpan), "00:00:01", "00:05:00")] public TimeSpan Timeout { get; set; } = TimeSpan.FromSeconds(30);
        public string? Proxy { get; set; }
        [Required, MinLength(1)] public string[]? Alarm { get; set; }
    }

    const string Ours = """{ "Prices": { "Url": "https://prices.example/", "PerSecond": 50, "Timeout": "00:00:30", "Alarm": [ "dev@us.example", "night@us.example" ] } }""";

    static ServiceProvider Host(string theirs, bool strict = false)
    {
        var c = new ConfigurationBuilder().AddJsonStream(new MemoryStream(Encoding(Ours))).AddJsonStream(new MemoryStream(Encoding(theirs))).Build();
        var s = new ServiceCollection(); s.AddSingleton<IConfiguration>(c); s.AddOptions<Prices>().BindConfiguration("Prices", o => o.ErrorOnUnknownConfiguration = strict).ValidateDataAnnotations().ValidateOnStart(); return s.BuildServiceProvider();
        static byte[] Encoding(string t) => System.Text.Encoding.UTF8.GetBytes(t);
    }
    static void Show(string what, string theirs, bool strict = false)
    {
        Console.WriteLine($"\n{what}\n   theirs: {theirs}");
        try { var p = Host(theirs, strict).GetRequiredService<IOptions<Prices>>().Value; Console.WriteLine($"   Url={p.Url}  PerSecond={p.PerSecond}  Timeout={p.Timeout}  Proxy={p.Proxy ?? "(none)"}  Alarm=[{string.Join(", ", p.Alarm)}]"); }
        catch (Exception e) { for (Exception? x = e; x is not null; x = x.InnerException) { Console.WriteLine($"   {x.GetType().Name}: {x.Message}"); } }
    }

    public static async Task Run()
    {
        Show("a slip of the pen", """{ "Prices": { "Url": "https://prices.corp.example/", "Proxi": "http://proxy.corp.example:3128" } }""");
        Show("the same, strict", """{ "Prices": { "Url": "https://prices.corp.example/", "Proxi": "http://proxy.corp.example:3128" } }""", strict: true);
        Show("thirty what?", """{ "Prices": { "Timeout": "30" } }""");
        Show("their list has one address, ours has two", """{ "Prices": { "Alarm": [ "it@corp.example" ] } }""");
        Show("an empty list", """{ "Prices": { "Alarm": [] } }""");
        Show("an address without https://", """{ "Prices": { "Url": "prices.corp.example" } }""");
        Show("a word where a number should be", """{ "Prices": { "PerSecond": "fifty" } }""");

        Console.WriteLine("\n-- the careful one: our list isn't in our file any more, and thirty days are too long");
        foreach (var theirs in new[] { """{ "Prices": { "Url": "prices.corp.example", "Timeout": "30", "Alarm": [] } }""", """{ "Prices": { "Url": "https://prices.corp.example/", "Proxi": "x", "Alarm": [ "it@corp.example" ] } }""", """{ "Prices": { "Url": "https://prices.corp.example/", "Timeout": "00:00:30", "Alarm": [ "it@corp.example" ] } }""" })
        {
            var c1 = new ConfigurationBuilder().AddJsonStream(new MemoryStream(System.Text.Encoding.UTF8.GetBytes(theirs))).Build(); var s1 = new ServiceCollection(); s1.AddSingleton<IConfiguration>(c1);
            s1.AddOptions<Careful>().BindConfiguration("Prices", o => o.ErrorOnUnknownConfiguration = true).ValidateDataAnnotations().ValidateOnStart(); Console.WriteLine($"   theirs: {theirs}");
            try { var p = s1.BuildServiceProvider().GetRequiredService<IOptions<Careful>>().Value; Console.WriteLine($"   starts: Timeout={p.Timeout}  Alarm=[{string.Join(", ", p.Alarm!)}]"); }
            catch (OptionsValidationException e) { foreach (var f in e.Failures) { Console.WriteLine($"   doesn't start: {f}"); } }
            catch (Exception e) { Console.WriteLine($"   doesn't start: {e.Message}"); }
        }

        Console.WriteLine("\nwhere does each value come from?");
        var dir = Directory.CreateTempSubdirectory("onsite").FullName; string At(string f, string t) { var p = Path.Combine(dir, f); Directory.CreateDirectory(Path.GetDirectoryName(p)!); File.WriteAllText(p, t); return p; }
        At("app/appsettings.json", Ours); At("etc/portal.json", """{ "Prices": { "Url": "https://prices.corp.example/", "PerSecond": 20 } }"""); At("secrets/Sql__Password", "Winter;2009!"); Environment.SetEnvironmentVariable("PORTAL_Prices__PerSecond", "5");
        var c = new ConfigurationBuilder().AddJsonFile(Path.Combine(dir, "app/appsettings.json")).AddJsonFile(Path.Combine(dir, "etc/portal.json")).AddKeyPerFile(Path.Combine(dir, "secrets")).AddEnvironmentVariables("PORTAL_").Build();
        Console.WriteLine(c.GetDebugView(v => v.Path.Contains("Password") ? "***" : v.Value ?? "")); Directory.Delete(dir, true);

        Console.WriteLine("a password with a semicolon"); const string password = "Winter;2009!";
        try { _ = new SqlConnectionStringBuilder($"Server=sql07;Database=portal;User Id=portal;Password={password}"); Console.WriteLine("   fine"); } catch (Exception e) { Console.WriteLine($"   glued together: {e.GetType().Name}: {e.Message}"); }
        Console.WriteLine($"   with the builder: {new SqlConnectionStringBuilder { DataSource = "sql07", InitialCatalog = "portal", UserID = "portal", Password = password }.ConnectionString}");
        const string tricky = "Winter;Database=master"; Console.WriteLine($"   and this one:     {new SqlConnectionStringBuilder($"Server=sql07;Database=portal;User Id=portal;Password={tricky}").InitialCatalog} is the database now");

        if (Environment.GetEnvironmentVariable("SQL") is { } sql)
        {
            var ways = new List<string> { "", "TrustServerCertificate=True", "Encrypt=False" }; if (Environment.GetEnvironmentVariable("PIN") is { } pin) { ways.AddRange(pin.Split(':').Select(f => $"ServerCertificate={f}")); }   // PIN=theirs.pem:another.pem
            foreach (var more in ways)
            {
                try { await using var x = new SqlConnection($"{sql};{more}"); await x.OpenAsync(); await using var q = new SqlCommand("SELECT encrypt_option + ' ' + auth_scheme FROM sys.dm_exec_connections WHERE session_id = @@SPID", x); Console.WriteLine($"\nSQL Server, {(more == "" ? "nothing said" : more)}: open, encrypted: {await q.ExecuteScalarAsync()}"); }
                catch (SqlException e) { Console.WriteLine($"\nSQL Server, {(more == "" ? "nothing said" : more)}: {e.Message}"); }
            }
        }
    }
}
