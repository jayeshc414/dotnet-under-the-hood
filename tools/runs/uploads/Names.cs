using System.Diagnostics;
using System.Net;
using System.Text;

namespace Uploads;

/// <summary>The name and the type come from the sender. So does everything in the file.</summary>
public static class Names
{
    static readonly (string Type, byte[] Start)[] Known = [("image/png", [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A]), ("image/jpeg", [0xFF, 0xD8, 0xFF]), ("application/pdf", "%PDF-"u8.ToArray()), ("application/zip (also .docx, .xlsx)", [0x50, 0x4B, 0x03, 0x04]), ("a Windows program", "MZ"u8.ToArray())];
    public static string LooksLike(byte[] bytes) => Known.FirstOrDefault(k => bytes.AsSpan().StartsWith(k.Start)).Type ?? "nothing we know";

    public static Task RunAsync()
    {
        var root = "/srv/uploads";
        foreach (var name in new[] { "holiday.png", "../../app/appsettings.json", "/etc/cron.d/job", "..\\..\\web.config", "invoice.pdf.exe", "CON", "a/b.png", "photo.png\0.exe" })
        {
            string Combine(string n) { try { return Path.GetFullPath(Path.Combine(root, n)); } catch (Exception e) { return e.GetType().Name; } }
            var plain = Combine(name); var cut = Combine(Path.GetFileName(name));
            Console.WriteLine($"  {name.Replace("\0", "\\0")}: Path.Combine -> {plain.Replace("\0", "\\0")}{(plain.StartsWith(root + "/") || plain[0] != '/' ? "" : "   OUTSIDE")}; with GetFileName -> {cut.Replace("\0", "\\0")}");
        }
        (string Name, string Says, byte[] Bytes)[] files =
        [
            ("photo.png", "image/png", [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 0, 0]), ("photo.png", "image/png", Encoding.UTF8.GetBytes("MZ\x90 a program")), ("photo.png", "image/png", Encoding.UTF8.GetBytes("<html><script>…")),
            ("logo.svg", "image/svg+xml", Encoding.UTF8.GetBytes("<svg xmlns=…><script>…")), ("report.pdf", "application/pdf", "%PDF-1.7 …"u8.ToArray()), ("polyglot.png", "image/png", [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, .. "<script>…</script>"u8.ToArray()]),
        ];
        foreach (var f in files) Console.WriteLine($"  {f.Name}, says {f.Says}: starts like {LooksLike(f.Bytes)}");
        // a file that is small until somebody opens it
        var zip = new MemoryStream(); using (var z = new System.IO.Compression.ZipArchive(zip, System.IO.Compression.ZipArchiveMode.Create, true)) { using var e = z.CreateEntry("all.csv", System.IO.Compression.CompressionLevel.Optimal).Open(); var zeros = new byte[1_000_000]; for (var i = 0; i < 1000; i++) e.Write(zeros); }
        zip.Position = 0; using (var z = new System.IO.Compression.ZipArchive(zip)) Console.WriteLine($"  a zip of {zip.Length / 1e6:0.00} MB says it unpacks to {z.Entries[0].Length / 1e6:0} MB");
        return Task.CompletedTask;
    }

    /// <summary>The shop shows what its customers have uploaded. One of them has put a script into the picture.</summary>
    public static async Task OpenAsync()
    {
        const string Svg = """<svg xmlns="http://www.w3.org/2000/svg" width="80" height="80"><circle cx="40" cy="40" r="30"/><script>document.documentElement.setAttribute('data-took', document.cookie || '(no cookie)')</script></svg>""";
        var b = WebApplication.CreateBuilder(); b.Logging.ClearProviders(); b.WebHost.UseKestrel(k => { k.Listen(IPAddress.Loopback, 18690); k.Listen(IPAddress.Loopback, 18691); });
        var app = b.Build();
        app.MapGet("/login", (HttpResponse r) => { r.Cookies.Append("theme", "dark-7"); return "ok"; });       // a cookie that scripts may read
        app.MapGet("/plain/logo.svg", () => Results.Text(Svg, "image/svg+xml"));
        app.MapGet("/download/logo.svg", () => Results.File(Encoding.UTF8.GetBytes(Svg), "image/svg+xml", "logo.svg"));
        app.MapGet("/csp/logo.svg", (HttpResponse r) => { r.Headers.ContentSecurityPolicy = "sandbox; default-src 'none'"; return Results.Text(Svg, "image/svg+xml"); });
        app.MapGet("/notpng/photo.png", () => Results.Text(Svg, "image/png"));
        app.MapGet("/page", () => Results.Content("<h1>Profile</h1><img src='/plain/logo.svg'>", "text/html"));
        await app.StartAsync();
        using var p = Process.Start(new ProcessStartInfo("node", [Path.Combine(AppContext.BaseDirectory, "open.js"), "http://127.0.0.1:18690", "http://localhost:18691"]) { RedirectStandardOutput = true })!;
        Console.Write(await p.StandardOutput.ReadToEndAsync()); await p.WaitForExitAsync(); await app.DisposeAsync();
    }
}
