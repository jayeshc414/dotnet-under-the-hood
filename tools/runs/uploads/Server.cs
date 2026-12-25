using System.Net;
using System.Runtime.CompilerServices;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.Net.Http.Headers;

namespace Uploads;

/// <summary>Takes files in four ways, and gives rows away in three. Everything ends up in one folder.</summary>
public static class Server
{
    public record InJson(string Name, byte[] Content);
    public record Row(int Id, string Customer, decimal Total, DateTime Placed);

    public static async IAsyncEnumerable<Row> RowsAsync(int count, [EnumeratorCancellation] CancellationToken stop = default)
    {
        for (var i = 1; i <= count; i++) { if (i % 1000 == 0) await Task.Delay(1, stop); yield return new(i, $"Customer {i % 5000}", i % 900 + 0.5m, new DateTime(2026, 1, 1).AddMinutes(i)); }          // a reader that gets its rows bit by bit
    }

    public static async Task RunAsync(string[] a)
    {
        var (port, folder, open) = (int.Parse(a[1]), a[2], a.Contains("open"));
        var b = WebApplication.CreateBuilder(); b.Logging.ClearProviders(); b.WebHost.UseKestrel(k => { k.Listen(IPAddress.Loopback, port); if (open) k.Limits.MaxRequestBodySize = null; });
        if (open) b.Services.Configure<FormOptions>(o => o.MultipartBodyLengthLimit = long.MaxValue);
        var app = b.Build(); long Now() => long.Parse(File.ReadLines("/proc/self/status").First(l => l.StartsWith("VmHWM")).Split(' ', StringSplitOptions.RemoveEmptyEntries)[1]) / 1024;

        app.MapGet("/memory", () => new { peak = Now(), allocated = GC.GetTotalAllocatedBytes() / 1_000_000, written = long.Parse(File.ReadLines("/proc/self/io").First(l => l.StartsWith("wchar")).Split(' ')[1]) / 1_000_000 });
        app.MapPost("/json", async (InJson f) => { await File.WriteAllBytesAsync(Path.Combine(folder, Path.GetRandomFileName()), f.Content); return Results.Ok(f.Content.Length); });
        app.MapPost("/form", async (IFormFile file) => { await using var to = File.Create(Path.Combine(folder, Path.GetRandomFileName())); await file.CopyToAsync(to); return Results.Ok(file.Length); }).DisableAntiforgery();
        app.MapPost("/parts", async (HttpRequest r) =>
        {
            var reader = new MultipartReader(HeaderUtilities.RemoveQuotes(MediaTypeHeaderValue.Parse(r.ContentType).Boundary).Value!, r.Body); var n = 0L;
            while (await reader.ReadNextSectionAsync(r.HttpContext.RequestAborted) is { } part)
            {
                if (part.GetContentDispositionHeader() is not { } d || !d.IsFileDisposition()) continue;
                await using var to = File.Create(Path.Combine(folder, Path.GetRandomFileName())); await part.Body.CopyToAsync(to); n += to.Length;
            }
            return Results.Ok(n);
        });
        app.MapPut("/files", async (HttpRequest r) => { await using var to = File.Create(Path.Combine(folder, Path.GetRandomFileName())); await r.Body.CopyToAsync(to); return Results.Ok(to.Length); });

        app.MapGet("/export/list", async (int n) => { var all = new List<Row>(); await foreach (var row in RowsAsync(n)) all.Add(row); return Results.Json(all); });
        app.MapGet("/export/stream", (int n) => Results.Json(RowsAsync(n)));
        app.MapGet("/export/breaks", (int n) => { async IAsyncEnumerable<Row> Some() { await foreach (var row in RowsAsync(n)) { if (row.Id == n / 2) throw new TimeoutException("the database doesn't answer any more"); yield return row; } } return Results.Json(Some()); });
        app.MapGet("/export/csv", async (int n, HttpResponse r) =>
        {
            r.ContentType = "text/csv"; await using var w = new StreamWriter(r.Body, leaveOpen: true); await w.WriteLineAsync("id;customer;total;placed");
            await foreach (var row in RowsAsync(n, r.HttpContext.RequestAborted)) await w.WriteLineAsync(string.Create(System.Globalization.CultureInfo.InvariantCulture, $"{row.Id};{row.Customer};{row.Total};{row.Placed:s}"));
        });
        app.MapGet("/files/{name}", (string name) => Results.File(Path.Combine(folder, Path.GetFileName(name)), "application/octet-stream", enableRangeProcessing: true));
        await app.RunAsync();
    }
}
