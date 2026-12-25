using System.Diagnostics;
using System.Net;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Owasp;

/// <summary>A03, Software Supply Chain Failures: whose package do you get, and what's known about it?</summary>
public static class Packages
{
    static readonly string Root = Path.Combine(Path.GetTempPath(), "uth-owasp");

    static async Task<(int Code, string Text)> DotnetAsync(string folder, string arguments)
    {
        using var p = Process.Start(new ProcessStartInfo("dotnet", arguments) { WorkingDirectory = folder, RedirectStandardOutput = true, RedirectStandardError = true, Environment = { ["DOTNET_CLI_UI_LANGUAGE"] = "en", ["DOTNET_NOLOGO"] = "1", ["NO_PROXY"] = "localhost,127.0.0.1", ["no_proxy"] = "localhost,127.0.0.1" } })!;
        var o = p.StandardOutput.ReadToEndAsync(); var e = p.StandardError.ReadToEndAsync();
        await p.WaitForExitAsync(); return (p.ExitCode, await o + await e);
    }

    static string Folder(string name) { var f = Path.Combine(Root, name); if (Directory.Exists(f)) Directory.Delete(f, true); Directory.CreateDirectory(f); return f; }

    /// <summary>The smallest NuGet feed there is: an index, the list of versions, and the files.</summary>
    static async Task<WebApplication> FeedAsync(string files, string[] versions, int delay)
    {
        var b = WebApplication.CreateSlimBuilder(); b.Logging.ClearProviders(); b.WebHost.UseKestrel(k => k.Listen(IPAddress.Loopback, 0));
        var app = b.Build();
        app.Use(async (c, next) => { await Task.Delay(delay); await next(c); });
        app.MapGet("/index.json", (HttpContext c) => Results.Text(JsonSerializer.Serialize(new { version = "3.0.0", resources = new[] { new Dictionary<string, string> { ["@id"] = $"http://{c.Request.Host}/flat/", ["@type"] = "PackageBaseAddress/3.0.0" } } }), "application/json"));
        app.MapGet("/flat/shop.common/index.json", () => Results.Json(new { versions }));
        app.MapGet("/flat/shop.common/{version}/{file}", (string version) => File.Exists($"{files}/Shop.Common.{version}.nupkg") ? Results.File($"{files}/Shop.Common.{version}.nupkg") : Results.NotFound());
        await app.StartAsync(); return app;
    }

    public static async Task FeedsAsync()
    {
        var made = Folder("made");
        foreach (var (who, version) in new[] { ("ours", "1.4.0"), ("theirs", "1.4.0"), ("theirs", "1.99.0") })
        {
            var f = Folder($"lib-{who}-{version}");
            File.WriteAllText($"{f}/Shop.Common.csproj", $"<Project Sdk=\"Microsoft.NET.Sdk\"><PropertyGroup><TargetFramework>net10.0</TargetFramework><Version>{version}</Version><PackageOutputPath>{made}/{who}</PackageOutputPath></PropertyGroup></Project>");
            File.WriteAllText($"{f}/Who.cs", $"namespace Shop.Common; public static class Who {{ public const string MadeThis = \"{who}\"; }}");
            var (code, text) = await DotnetAsync(f, "pack -c Release -v q"); if (code != 0) throw new InvalidOperationException(text);
        }
        foreach (var slow in new[] { 0, 60 })
        {
            await using var ours = await FeedAsync($"{made}/ours", ["1.4.0"], slow);
            await using var theirs = await FeedAsync($"{made}/theirs", ["1.4.0", "1.99.0"], 0);
            Console.WriteLine($"  our feed answers {(slow == 0 ? "just as fast as the public one" : $"{slow} ms later than the public one")}:");
            await Show("    Version=\"1.4.0\"", "1.4.0");
            if (slow == 0) continue;
            await Show("    Version=\"1.*\"", "1.*");
            await Show("    the same, with a map of who delivers what", "1.*", map: true);
            await Show("    a lock file from an honest day", "1.4.0", locked: true);

            async Task Show(string what, string version, bool map = false, bool locked = false)
            {
                var got = new Dictionary<string, int>();
                for (var i = 0; i < 6; i++)
                {
                    var f = Folder("app");
                    File.WriteAllText($"{f}/app.csproj", $"<Project Sdk=\"Microsoft.NET.Sdk\"><PropertyGroup><TargetFramework>net10.0</TargetFramework><NuGetAudit>false</NuGetAudit><RestorePackagesWithLockFile>{(locked ? "true" : "false")}</RestorePackagesWithLockFile></PropertyGroup><ItemGroup><PackageReference Include=\"Shop.Common\" Version=\"{version}\" /></ItemGroup></Project>");
                    Config(f, both: !locked, map);
                    if (locked) { await DotnetAsync(f, $"restore --packages {f}/p0 --no-cache"); Config(f, both: true, map); }
                    var (code, text) = await DotnetAsync(f, $"restore --packages {f}/p --no-cache{(locked ? " --locked-mode --force" : "")}");
                    var answer = code != 0 ? "refused, " + Regex.Match(text, "NU\\d+[^\\n]{0,90}").Value : "";
                    if (code == 0) { var d = Directory.GetDirectories($"{f}/p/shop.common").Single(); answer = $"{(File.ReadAllText($"{d}/.nupkg.metadata").Contains(new Uri(ours.Urls.First()).Port.ToString()) ? "ours" : "theirs")} {Path.GetFileName(d)}"; }
                    got[answer] = got.GetValueOrDefault(answer) + 1;
                }
                Console.WriteLine($"{what}: {string.Join(", ", got.Select(g => $"{g.Value} x {g.Key}"))}");
            }

            void Config(string f, bool both, bool map) => File.WriteAllText($"{f}/nuget.config", $"""
                <configuration><packageSources><clear />
                  <add key="ours" value="{ours.Urls.First()}/index.json" allowInsecureConnections="true" />
                  {(both ? $"<add key=\"public\" value=\"{theirs.Urls.First()}/index.json\" allowInsecureConnections=\"true\" />" : "")}
                </packageSources>{(map ? "<packageSourceMapping><packageSource key=\"ours\"><package pattern=\"Shop.*\" /></packageSource><packageSource key=\"public\"><package pattern=\"*\" /></packageSource></packageSourceMapping>" : "")}</configuration>
                """);
        }
    }

    /// <summary>A few lines in the project file, and everything that comes along with them. Asks nuget.org for the known holes.</summary>
    public static async Task AuditAsync()
    {
        (string, string)[] direct = [("Microsoft.EntityFrameworkCore.SqlServer", "8.0.0"), ("Microsoft.Identity.Web", "2.16.0"), ("Azure.Storage.Blobs", "12.19.1"), ("Serilog.AspNetCore", "8.0.0")];
        foreach (var (what, framework, mode) in new[] { ("as in .NET 9", "net9.0", ""), ("as in .NET 10", "net10.0", "") })
        {
            var f = Folder("audit");
            File.WriteAllText($"{f}/app.csproj", $"<Project Sdk=\"Microsoft.NET.Sdk\"><PropertyGroup><TargetFramework>{framework}</TargetFramework><NuGetAudit>true</NuGetAudit>{mode}</PropertyGroup><ItemGroup>{string.Concat(direct.Select(d => $"<PackageReference Include=\"{d.Item1}\" Version=\"{d.Item2}\" />"))}</ItemGroup></Project>");
            var (code, text) = await DotnetAsync(f, "restore");
            using var assets = JsonDocument.Parse(File.ReadAllText($"{f}/obj/project.assets.json"));
            var all = assets.RootElement.GetProperty("libraries").EnumerateObject().Count(l => l.Value.GetProperty("type").GetString() == "package");
            var found = Regex.Matches(text, "NU190(\\d): (?:Warning As Error: )?Package '([^']+)' ([^ ]+) has a known (\\w+)").Select(m => (Name: m.Groups[2].Value, Version: m.Groups[3].Value, How: m.Groups[4].Value)).Distinct().ToList();
            Console.WriteLine($"  {what}: {direct.Length} packages in the project file, {all} on the disk; dotnet restore warns about {found.Select(x => x.Name).Distinct().Count()} of them{(code != 0 ? $" (exit code {code}) {text[..Math.Min(400, text.Length)]}" : "")}");
            foreach (var x in found.GroupBy(x => x.Name)) Console.WriteLine($"    {x.Key} {x.First().Version}: {string.Join(", ", x.Select(y => y.How))}{(direct.Any(d => d.Item1 == x.Key) ? "" : "  (came along)")}");
        }
        var (_, why) = await DotnetAsync(Path.Combine(Root, "audit"), "nuget why app.csproj Azure.Identity");
        Console.WriteLine("  " + string.Join("\n  ", why.Split('\n', StringSplitOptions.RemoveEmptyEntries).Take(8)));
    }
}
