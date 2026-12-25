using System.Diagnostics;
using System.Net.Http.Headers;

namespace Uploads;

/// <summary>The way out: 300,000 orders for a spreadsheet, and a film that somebody wants to watch from the middle.</summary>
public static class Export
{
    public static async Task RunAsync()
    {
        foreach (var way in new[] { "list", "stream", "csv" })
        {
            await using var s = await Running.StartAsync("open"); (await s.Client.GetAsync($"/export/{way}?n=1000")).Dispose(); var before = await s.MemoryAsync();
            var t = Stopwatch.StartNew(); using var r = await s.Client.GetAsync($"/export/{way}?n=300000", HttpCompletionOption.ResponseHeadersRead); await using var body = await r.Content.ReadAsStreamAsync();
            var buffer = new byte[81920]; long n = await body.ReadAsync(buffer); var first = t.ElapsedMilliseconds; int read; while ((read = await body.ReadAsync(buffer)) > 0) n += read;
            var after = await s.MemoryAsync(); Console.WriteLine($"  {way}: first byte after {first:N0} ms, all {n / 1e6:0.0} MB after {t.ElapsedMilliseconds:N0} ms; the server's peak {before.Peak} -> {after.Peak} MB");
        }
        await using (var s = await Running.StartAsync("open"))
        {
            using var r = await s.Client.GetAsync("/export/breaks?n=300000", HttpCompletionOption.ResponseHeadersRead); await using var body = await r.Content.ReadAsStreamAsync(); var buffer = new byte[81920]; long n = 0; int read; var end = "a proper end";
            try { while ((read = await body.ReadAsync(buffer)) > 0) n += read; } catch (Exception e) { end = $"{e.GetType().Name}: {e.Message}"; }
            Console.WriteLine($"  stream, the database goes away after half of it: status {(int)r.StatusCode}, {n / 1e6:0.0} MB, then {end}");
        }
        await using var f = await Running.StartAsync("open"); File.Copy(Ways.MakeFile(200), Path.Combine(f.Folder, "film.mp4"));
        foreach (var range in new[] { null, "bytes=150000000-150999999", "bytes=-1000", "bytes=300000000-" })
        {
            var ask = new HttpRequestMessage(HttpMethod.Get, "/files/film.mp4"); if (range is not null) ask.Headers.Range = RangeHeaderValue.Parse(range);
            using var r = await f.Client.SendAsync(ask, HttpCompletionOption.ResponseHeadersRead); Console.WriteLine($"  film, {range ?? "no range"}: {(int)r.StatusCode}, {r.Content.Headers.ContentLength:N0} bytes, {r.Content.Headers.ContentRange}");
        }
    }
}
