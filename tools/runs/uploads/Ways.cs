using System.Diagnostics;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;

namespace Uploads;

/// <summary>A server of its own for each measurement, so that its peak belongs to that way alone.</summary>
public sealed class Running : IAsyncDisposable
{
    static int _port = 20000 + Environment.ProcessId % 500 * 20;
    public required Process Process; public required HttpClient Client; public required string Folder;

    public static async Task<Running> StartAsync(params string[] more)
    {
        var port = Interlocked.Increment(ref _port); var folder = Directory.CreateTempSubdirectory("uth-uploads-").FullName;
        var p = Process.Start(new ProcessStartInfo(Environment.ProcessPath!, ["server", port.ToString(), folder, .. more]))!;
        var c = new HttpClient(new HttpClientHandler { UseProxy = false }) { BaseAddress = new Uri($"http://127.0.0.1:{port}"), Timeout = TimeSpan.FromMinutes(2) };
        for (var i = 0; i < 200; i++) { try { await c.GetStringAsync("/memory"); break; } catch (HttpRequestException) { await Task.Delay(50); } }
        return new() { Process = p, Client = c, Folder = folder };
    }

    public async Task<(long Peak, long Allocated, long Written)> MemoryAsync() { var m = await Client.GetFromJsonAsync<JsonElement>("/memory"); return (m.GetProperty("peak").GetInt64(), m.GetProperty("allocated").GetInt64(), m.GetProperty("written").GetInt64()); }
    public async ValueTask DisposeAsync() { Process.Kill(); await Process.WaitForExitAsync(); Process.Dispose(); Client.Dispose(); Directory.Delete(Folder, true); }
}

public static class Ways
{
    /// <summary>Random bytes, so that nothing on the way can make them smaller.</summary>
    public static string MakeFile(int megabytes)
    {
        var path = Path.Combine(Path.GetTempPath(), $"uth-{megabytes}mb.bin"); if (File.Exists(path) && new FileInfo(path).Length == megabytes * 1_000_000L) return path;
        using var f = File.Create(path); var block = new byte[1_000_000]; for (var i = 0; i < megabytes; i++) { Random.Shared.NextBytes(block); f.Write(block); }
        return path;
    }

    public static readonly (string What, Func<HttpClient, string, Task<HttpResponseMessage>> Send)[] All =
    [
        ("base64 in JSON", async (c, path) =>
        {
            // written by hand, bit by bit, so that the client doesn't need the memory as well
            var bytes = await File.ReadAllBytesAsync(path); var body = new MemoryStream(); await JsonSerializer.SerializeAsync(body, new Server.InJson("film.mp4", bytes), JsonSerializerOptions.Web); body.Position = 0;
            var content = new StreamContent(body); content.Headers.ContentType = new("application/json"); return await c.PostAsync("/json", content);
        }),
        ("IFormFile", (c, path) => c.PostAsync("/form", new MultipartFormDataContent { { new StreamContent(File.OpenRead(path)), "file", "film.mp4" } })),
        ("MultipartReader", (c, path) => c.PostAsync("/parts", new MultipartFormDataContent { { new StreamContent(File.OpenRead(path)), "file", "film.mp4" } })),
        ("the body is the file", (c, path) => { var s = new StreamContent(File.OpenRead(path)); s.Headers.ContentType = new MediaTypeHeaderValue("video/mp4"); return c.PutAsync("/files", s); }),
    ];

    public static async Task RunAsync()
    {
        var small = MakeFile(1); var file = MakeFile(200);
        foreach (var (what, send) in All)
        {
            await using var s = await Running.StartAsync("open"); using (var warm = await send(s.Client, small)) { }
            var before = await s.MemoryAsync(); var t = Stopwatch.StartNew(); using var r = await send(s.Client, file); var ms = t.ElapsedMilliseconds; var after = await s.MemoryAsync();
            Console.WriteLine($"  {what}: {(int)r.StatusCode}, {ms:N0} ms, {r.RequestMessage!.Content!.Headers.ContentLength / 1e6:0} MB sent; the server's peak {before.Peak} -> {after.Peak} MB, allocated {after.Allocated - before.Allocated:N0} MB, written {after.Written - before.Written:N0} MB");
        }
    }

    public static async Task ManyAsync()
    {
        var small = MakeFile(1); var file = MakeFile(25);
        foreach (var (what, send) in All)
        {
            await using var s = await Running.StartAsync("open"); using (var warm = await send(s.Client, small)) { }
            var before = await s.MemoryAsync(); var t = Stopwatch.StartNew(); var answers = await Task.WhenAll(Enumerable.Range(0, 20).Select(async _ => { using var r = await send(s.Client, file); return (int)r.StatusCode; }));
            var ms = t.ElapsedMilliseconds; var after = await s.MemoryAsync();
            Console.WriteLine($"  {what}: {answers.Count(x => x == 200)} of 20, {ms:N0} ms; the server's peak {before.Peak} -> {after.Peak} MB, written {after.Written - before.Written:N0} MB");
        }
    }
}
