using System.Buffers;
using System.Globalization;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace PerfLab;

/// <summary>The work of one order. NoInlining keeps the methods visible in a trace; otherwise the compiler puts some of them into their callers.</summary>
static class Order
{
    static readonly string[] Lines = [.. Enumerable.Range(1, 40).Select(i => $"SKU-{i:0000};{i % 5 + 1};{(i * 3.5).ToString(CultureInfo.InvariantCulture)}")];
    const string Pattern = @"^SKU-\d{4};\d+;\d+(\.\d+)?$"; static readonly Regex Once = new(Pattern, RegexOptions.Compiled); static long _log;

    /// <summary>Who is right about the time, one sampler or the other? A stopwatch around each method.</summary>
    public static void Truth()
    {
        var lines = Check(true); var total = Price(lines); (string Name, Action Work)[] parts = [("Check", () => Check(true)), ("Price", () => Price(lines)), ("WriteLog", () => WriteLog(total)), ("Send", () => Send(total))]; var times = new double[parts.Length];
        for (var round = 0; round < 9; round++) { for (var p = 0; p < parts.Length; p++) { var w = System.Diagnostics.Stopwatch.StartNew(); for (var i = 0; i < 20_000; i++) { parts[p].Work(); } times[p] = w.Elapsed.TotalMicroseconds / 20_000; } Thread.Sleep(150); }
        for (var p = 0; p < parts.Length; p++) { Console.WriteLine($"  {parts[p].Name,-9} {times[p],5:0.0} µs  {times[p] / times.Sum() * 100,3:0} %"); }
    }

    public static string Handle(bool once) { var lines = Check(once); var total = Price(lines); WriteLog(total); return Send(total); }
    [MethodImpl(MethodImplOptions.NoInlining)] static List<string> Check(bool once) { var good = new List<string>(); foreach (var line in Lines) { if (IsValid(line, once)) { good.Add(line); } } return good; }
    [MethodImpl(MethodImplOptions.NoInlining)] static bool IsValid(string line, bool once) => (once ? Once : new Regex(Pattern)).IsMatch(line);
    [MethodImpl(MethodImplOptions.NoInlining)] static double Price(List<string> lines) { var total = 0.0; foreach (var line in lines) { var p = line.Split(';'); total += int.Parse(p[1]) * double.Parse(p[2], CultureInfo.InvariantCulture) * Discount(p[0]); } return total; }
    [MethodImpl(MethodImplOptions.NoInlining)] static double Discount(string sku) { var h = 17; for (var r = 0; r < 60; r++) { foreach (var c in sku) { h = h * 31 + c; } } return h % 2 == 0 ? 0.9 : 1.0; }
    [MethodImpl(MethodImplOptions.NoInlining)] static void WriteLog(double total) { var text = new StringBuilder(); for (var i = 0; i < 20; i++) { text.Append("order ").Append(total).Append("; "); } Interlocked.Add(ref _log, text.ToString().Length); }
    [MethodImpl(MethodImplOptions.NoInlining)] static string Send(double total) => JsonSerializer.Serialize(new { total, lines = Lines.Take(10) });
}

/// <summary>The same list of 2,000 orders as CSV, written in four ways.</summary>
static class Export
{
    record Row(int Id, string Customer, decimal Total, DateTime At);
    static readonly Row[] Rows = [.. Enumerable.Range(1, 2_000).Select(i => new Row(i, "Customer " + i % 97, i * 1.25m, new DateTime(2026, 12, 1).AddMinutes(i)))];

    public static async Task HandleAsync(string version, HttpContext c)
    {
        c.Response.ContentType = "text/csv"; var ct = c.RequestAborted;
        switch (version)
        {
            case "plus": { var text = ""; foreach (var r in Rows) { text += r.Id + ";" + r.Customer + ";" + r.Total + ";" + r.At.ToString("O") + "\n"; } await c.Response.WriteAsync(text, ct); break; }
            case "builder": { var text = new StringBuilder(); foreach (var r in Rows) { text.Append(r.Id + ";" + r.Customer + ";" + r.Total + ";" + r.At.ToString("O") + "\n"); } await c.Response.WriteAsync(text.ToString(), ct); break; }
            case "lines": { foreach (var chunk in Rows.Chunk(100)) { var text = new StringBuilder(); foreach (var r in chunk) { text.Append(CultureInfo.InvariantCulture, $"{r.Id};{r.Customer};{r.Total};{r.At:O}\n"); } await c.Response.WriteAsync(text.ToString(), ct); } break; }
            default: { var w = c.Response.BodyWriter; var n = 0; foreach (var r in Rows) { Write(w, r); if (++n % 200 == 0) { await w.FlushAsync(ct); } } await w.FlushAsync(ct); break; }
        }
    }
    /// <summary>Straight into the buffer of the response, without a string in between.</summary>
    static void Write(IBufferWriter<byte> w, Row r) { var span = w.GetSpan(256); System.Text.Unicode.Utf8.TryWrite(span, CultureInfo.InvariantCulture, $"{r.Id};{r.Customer};{r.Total};{r.At:O}\n", out var n); w.Advance(n); }
}
