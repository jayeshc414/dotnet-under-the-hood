using System.Diagnostics;
using System.Text;

static class Persisting
{
    static string Aof(string dir) => Path.Combine(dir, "appendonlydir");
    static string LastIncr(string dir) => Directory.GetFiles(Aof(dir), "*.incr.aof").OrderBy(f => f.Length).ThenBy(f => f).Last();

    /// <summary>What the client sends, and what is written down.</summary>
    public static async Task Log()
    {
        await using var server = await Server.Start("--appendonly", "yes");
        using var c = await server.Connect();
        foreach (var command in new[] { "SET session:1 ada EX 60", "SADD colours red green blue", "SPOP colours", "INCRBYFLOAT price 0.1", "INCRBYFLOAT price 0.2", "RPUSH jobs a", "BLPOP jobs 0", "XADD log * by ada" })
        {
            var before = new FileInfo(LastIncr(server.Dir)).Length;
            var reply = await c.Send(command.Split(' '));
            var text = Encoding.UTF8.GetString(File.ReadAllBytes(LastIncr(server.Dir)).AsSpan((int)before));
            var words = text.Split("\r\n").Where(l => l.Length > 0 && l[0] is not ('*' or '$'));
            Console.WriteLine($"{command,-32} -> {reply,-18} written: {string.Join(' ', words)}");
        }
    }

    /// <summary>Writes a second and how many of them share one fsync.</summary>
    public static async Task Fsync()
    {
        foreach (var policy in new[] { "no", "everysec", "always" })
        {
            foreach (var clients in new[] { 1, 50 })
            {
                await using var server = await Server.Start("--appendonly", "yes", "--appendfsync", policy);
                using var admin = await server.Connect();
                async Task<long> For(double seconds)
                {
                    long done = 0;
                    var stop = Stopwatch.GetTimestamp() + (long)(seconds * Stopwatch.Frequency);
                    await Task.WhenAll(Enumerable.Range(0, clients).Select(async n =>
                    {
                        using var c = await server.Connect();
                        while (Stopwatch.GetTimestamp() < stop) { await c.Send("SET", $"k{n}", "0123456789abcdef"); Interlocked.Increment(ref done); }
                    }));
                    return done;
                }
                await For(1);
                var rates = new List<double>();
                double perSync = 0;
                for (var round = 0; round < 3; round++)
                {
                    var syncs = long.Parse(await admin.Info("aof_fsyncs"));
                    var writes = await For(2);
                    syncs = long.Parse(await admin.Info("aof_fsyncs")) - syncs;
                    rates.Add(writes / 2.0);
                    perSync = writes / (double)Math.Max(1, syncs);
                }
                Console.WriteLine($"{policy}, {clients} clients: {rates.Order().ElementAt(1):N0} writes a second, {perSync:N1} writes per fsync");
            }
        }
    }

    /// <summary>kill -9 in the middle of writing: is everything that was answered still there?</summary>
    public static async Task Kill()
    {
        foreach (var options in new[] { new[] { "--appendonly", "no", "--save", "1 1" }, ["--appendonly", "yes", "--appendfsync", "no"], ["--appendonly", "yes", "--appendfsync", "everysec"], ["--appendonly", "yes", "--appendfsync", "always"] })
        {
            var dir = Server.NewDir();
            long answered = 0;
            await using (var server = await Server.StartIn(dir, options))
            {
                var writing = Task.Run(async () =>
                {
                    using var c = await server.Connect();
                    try { while (true) { answered = long.Parse(await c.Send("INCR", "n")); } }
                    catch (Exception e) when (e is EndOfStreamException or System.Net.Sockets.SocketException) { }
                });
                await Task.Delay(3_700);
                server.Kill();
                await writing;
            }
            await using var again = await Server.StartIn(dir, options);
            using var reader = await again.Connect();
            var found = await reader.Send("GET", "n") is var n && n == "(nil)" ? "0" : n;
            Console.WriteLine($"{string.Join(' ', options)}: answered {answered:N0}, there after the restart {long.Parse(found):N0}, missing {Math.Max(0, answered - long.Parse(found)):N0}");
        }
    }

    /// <summary>A snapshot: how long everybody waits, and how long the writing takes beside them.</summary>
    public static async Task Pause()
    {
        foreach (var keys in new[] { 10_000, 100_000, 1_000_000 })
        {
            await using var server = await Server.Start();
            using var c = await server.Connect();
            using var other = await server.Connect();
            await c.Send("DEBUG", "POPULATE", $"{keys}", "key", "16");
            var pauses = new List<double>();
            var totals = new List<double>();
            var worst = new List<double>();
            for (var round = 0; round < 5; round++)
            {
                var stop = false;
                var pinging = Task.Run(async () =>
                {
                    var longest = 0.0;
                    while (!Volatile.Read(ref stop))
                    {
                        var start = Stopwatch.GetTimestamp();
                        await other.Send("PING");
                        longest = Math.Max(longest, Stopwatch.GetElapsedTime(start).TotalMilliseconds);
                    }
                    return longest;
                });
                await Task.Delay(100);
                var begin = Stopwatch.GetTimestamp();
                await c.Send("BGSAVE");
                while (await c.Info("rdb_bgsave_in_progress") == "1") { await Task.Delay(5); }
                totals.Add(Stopwatch.GetElapsedTime(begin).TotalMilliseconds);
                Volatile.Write(ref stop, true);
                worst.Add(await pinging);
                pauses.Add(double.Parse(await c.Info("rdb_last_capture_pause_usec")) / 1000);
            }
            static double Middle(List<double> x) => x.Order().ElementAt(x.Count / 2);
            Console.WriteLine($"{keys:N0} keys: capture {Middle(pauses):0.0} ms, until the file is safe {Middle(totals):0} ms, longest PING meanwhile {Middle(worst):0.0} ms, file {new FileInfo(Path.Combine(server.Dir, "dump.rcdb")).Length / 1e6:0.0} MB");
        }
    }

    /// <summary>One counter, many lines: the log before and after a rewrite.</summary>
    public static async Task Rewrite()
    {
        await using var server = await Server.Start("--appendonly", "yes");
        using var c = await server.Connect();
        string Manifest() => File.ReadAllText(Path.Combine(Aof(server.Dir), "appendonly.aof.manifest")).Trim().Replace("\n", " | ");
        long Size() => Directory.GetFiles(Aof(server.Dir)).Where(f => !f.EndsWith("manifest", StringComparison.Ordinal)).Sum(f => new FileInfo(f).Length);
        for (var i = 0; i < 100_000; i += 100) { await c.Raw(Encoding.ASCII.GetBytes(string.Concat(Enumerable.Repeat("*2\r\n$4\r\nINCR\r\n$5\r\nviews\r\n", 100))), 100); }
        Console.WriteLine($"100,000 INCR: {Size():N0} bytes, {Manifest()}");
        // Enough keys that the background part can be watched.
        await c.Send("DEBUG", "POPULATE", "1000000", "key", "16");
        await c.Send("BGREWRITEAOF");
        var during = Manifest();
        for (var i = 0; i < 5; i++) { await c.Send("INCR", "views"); }
        Console.WriteLine($"during: {during}, in progress: {await c.Info("aof_rewrite_in_progress")}");
        while (await c.Info("aof_rewrite_in_progress") == "1") { await Task.Delay(10); }
        Console.WriteLine($"after: {Manifest()}, {Size():N0} bytes with a million other keys, files {string.Join(", ", Directory.GetFiles(Aof(server.Dir)).Select(f => $"{Path.GetFileName(f)} {new FileInfo(f).Length}"))}");
        await using var small = await Server.Start("--appendonly", "yes");
        using var s = await small.Connect();
        for (var i = 0; i < 100_000; i += 100) { await s.Raw(Encoding.ASCII.GetBytes(string.Concat(Enumerable.Repeat("*2\r\n$4\r\nINCR\r\n$5\r\nviews\r\n", 100))), 100); }
        await s.Send("BGREWRITEAOF");
        while (await s.Info("aof_rewrite_in_progress") == "1") { await Task.Delay(10); }
        Console.WriteLine($"only the counter, rewritten: {string.Join(", ", Directory.GetFiles(Aof(small.Dir)).Select(f => $"{Path.GetFileName(f)} {new FileInfo(f).Length} bytes"))}");
    }

    /// <summary>A log that ends in the middle of a command, and one that is broken in its middle.</summary>
    public static async Task Torn()
    {
        var dir = Server.NewDir();
        await using (var server = await Server.StartIn(dir, "--appendonly", "yes"))
        {
            using var c = await server.Connect();
            await c.Send("SET", "a", "1");
            await c.Send("SET", "b", "2");
            server.Kill();
        }
        var file = LastIncr(dir);
        var whole = File.ReadAllBytes(file);
        File.AppendAllText(file, "*3\r\n$3\r\nSET\r\n$1\r\nc\r\n$5\r\nhal");
        Console.WriteLine($"whole {whole.Length} bytes, torn {new FileInfo(file).Length} bytes");
        await using (var server = await Server.StartIn(dir, "--appendonly", "yes"))
        {
            using var c = await server.Connect();
            Console.WriteLine($"a={await c.Send("GET", "a")} b={await c.Send("GET", "b")} c={await c.Send("GET", "c")}, file now {new FileInfo(file).Length} bytes; {server.Output.Split('\n').First(l => l.Contains("!!!")).Trim()}");
            server.Kill();
        }
        // An open transaction goes as a whole.
        File.WriteAllBytes(file, [.. whole, .. Encoding.ASCII.GetBytes("*1\r\n$5\r\nMULTI\r\n*3\r\n$3\r\nSET\r\n$1\r\na\r\n$1\r\n9\r\n")]);
        await using (var server = await Server.StartIn(dir, "--appendonly", "yes"))
        {
            using var c = await server.Connect();
            Console.WriteLine($"MULTI without EXEC: a={await c.Send("GET", "a")}, file now {new FileInfo(file).Length} bytes");
            server.Kill();
        }
        var broken = whole.ToArray();
        broken[Array.IndexOf(broken, (byte)'$')] = (byte)'#';
        File.WriteAllBytes(file, broken);
        try { await using var server = await Server.StartIn(dir, "--appendonly", "yes"); Console.WriteLine("started"); }
        catch (InvalidOperationException e) { Console.WriteLine(e.Message.Split('\n').First(l => l.Contains("bad format")).Trim()); }
    }
}
