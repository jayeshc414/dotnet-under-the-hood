using System.Diagnostics;
using System.Text;

/// <summary>The old system copies the file over a slow line. When do we read it, and how much is there by then?</summary>
static class Half
{
    // About four seconds for the whole file, with a pause in the middle of three (a hiccup in the network).
    static async Task Write(string path, bool pause, Action<double>? done = null)
    {
        var bytes = Encoding.UTF8.GetBytes(Articles.Csv()); var clock = Stopwatch.StartNew();
        await using (var f = new FileStream(path, FileMode.Create, FileAccess.Write, FileShare.ReadWrite))
        {
            for (var i = 0; i < 40; i++)
            {
                var from = bytes.Length * i / 40; await f.WriteAsync(bytes.AsMemory(from, bytes.Length * (i + 1) / 40 - from)); await f.FlushAsync();
                await Task.Delay(100); if (pause && i == 23) { await Task.Delay(3000); }
            }
        }
        done?.Invoke(clock.Elapsed.TotalSeconds);
    }
    static int Rows(string path) { using var r = new StreamReader(new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite)); var n = 0; while (r.ReadLine() is not null) { n++; } return Math.Max(0, n - 1); }

    public static async Task Run(string dir)
    {
        var all = Rows(await Whole(dir)); Console.WriteLine($"the whole file: {all:N0} lines after the head, {new FileInfo(Path.Combine(dir, "whole.csv")).Length / 1024.0 / 1024:0.0} MB");
        foreach (var (name, pause) in new[] { ("as soon as it's there", false), ("every 2 seconds", false), ("size the same for 1 second", false), ("size the same for 1 second, with a hiccup", true), ("other name, then renamed", true), ("a second file says it's done", true) })
        {
            var d = Directory.CreateDirectory(Path.Combine(dir, Guid.NewGuid().ToString("N"))).FullName; var final = Path.Combine(d, "prices.csv"); var clock = Stopwatch.StartNew(); double at = 0, end = 0; var got = -1;
            Task writer; TaskCompletionSource seen = new();
            using var watch = new FileSystemWatcher(d); watch.Created += (_, _) => seen.TrySetResult(); watch.Renamed += (_, _) => { }; watch.EnableRaisingEvents = true;
            if (name.StartsWith("other")) { writer = Write(final + ".part", pause).ContinueWith(_ => { File.Move(final + ".part", final); end = clock.Elapsed.TotalSeconds; }); while (!File.Exists(final)) { await Task.Delay(20); } }
            else if (name.StartsWith("a second")) { writer = Write(final, pause).ContinueWith(_ => { File.WriteAllText(final + ".done", ""); end = clock.Elapsed.TotalSeconds; }); while (!File.Exists(final + ".done")) { await Task.Delay(20); } }
            else
            {
                writer = Write(final, pause, s => end = clock.Elapsed.TotalSeconds); await seen.Task;
                if (name.StartsWith("every")) { await Task.Delay(2000); }
                if (name.StartsWith("size")) { long last = -1; while (true) { var now = new FileInfo(final).Length; if (now == last) { break; } last = now; await Task.Delay(1000); } }
            }
            at = clock.Elapsed.TotalSeconds; got = Rows(final); await writer;
            Console.WriteLine($"{name,-42} read after {at:0.0} s: {got,6:N0} of {all:N0} lines{(got < all ? "   and no error" : "")}   (written in {end:0.0} s)");
        }
    }
    static async Task<string> Whole(string dir) { var p = Path.Combine(dir, "whole.csv"); await File.WriteAllTextAsync(p, Articles.Csv()); return p; }
}
