using System.Buffers;
using System.Diagnostics;
using System.IO.Pipelines;
using System.Text;
using RedisClone.Protocol;

static class Parsing
{
    static byte[] Command(params string[] args)
    {
        var sb = new StringBuilder().Append('*').Append(args.Length).Append("\r\n");
        foreach (var a in args) { sb.Append('$').Append(Encoding.UTF8.GetByteCount(a)).Append("\r\n").Append(a).Append("\r\n"); }
        return Encoding.UTF8.GetBytes(sb.ToString());
    }

    static ReadOnlySequence<byte> Segments(params ReadOnlyMemory<byte>[] parts)
    {
        var first = new Segment(parts[0], null);
        var last = first;
        foreach (var p in parts.Skip(1)) { last = new Segment(p, last); }
        return new(first, 0, last, last.Memory.Length);
    }

    sealed class Segment : ReadOnlySequenceSegment<byte>
    {
        public Segment(ReadOnlyMemory<byte> memory, Segment? before)
        {
            Memory = memory;
            if (before is null) { return; }
            RunningIndex = before.RunningIndex + before.Memory.Length;
            before.Next = this;
        }
    }

    /// <summary>One command, cut at every place, as TCP may do it.</summary>
    public static Task Cuts()
    {
        var bytes = Command("SET", "greeting", "hello");
        Console.WriteLine($"{bytes.Length} bytes: {Encoding.UTF8.GetString(bytes).Replace("\r\n", "\\r\\n")}");
        using var batch = new RequestBatch();
        int patient = 0, whole = 0, copied = 0;
        for (var cut = 1; cut < bytes.Length; cut++)
        {
            batch.Reset();
            var part = new ReadOnlySequence<byte>(bytes, 0, cut);
            var status = CommandParser.TryParse(ref part, batch, out _);
            if (status == ParseStatus.Incomplete && part.Length == cut && batch.Count == 0) { patient++; }
            var both = Segments(bytes.AsMemory(0, cut), bytes.AsMemory(cut));
            if (CommandParser.TryParse(ref both, batch, out _) == ParseStatus.Complete && batch[0].Length == 3 && Encoding.UTF8.GetString(batch[0][2].Span) == "hello") { whole++; }
            if (!batch.Arena.IsEmpty) { copied++; }
        }
        Console.WriteLine($"cuts: {bytes.Length - 1}, first half alone Incomplete with nothing consumed: {patient}, right after the second half: {whole}, needed a copy of an argument: {copied}");
        return Task.CompletedTask;
    }

    /// <summary>What a command costs, with strings and with slices.</summary>
    public static Task Garbage()
    {
        const int count = 100_000;
        var input = Enumerable.Repeat(Command("GET", "user:1234"), 100).SelectMany(b => b).ToArray();
        using var batch = new RequestBatch();
        void Slices()
        {
            var buffer = new ReadOnlySequence<byte>(input);
            batch.Reset();
            while (!buffer.IsEmpty) { CommandParser.TryParse(ref buffer, batch, out _); }
        }
        var found = 0;
        void Strings()
        {
            var parts = Encoding.UTF8.GetString(input).Split("\r\n");
            for (var i = 0; i + 1 < parts.Length;)
            {
                var n = int.Parse(parts[i][1..]);
                var args = new string[n];
                for (var a = 0; a < n; a++) { args[a] = parts[i + 2 + 2 * a]; }
                i += 1 + 2 * n;
                found += args.Length;
            }
        }
        foreach (var (name, work) in new (string, Action)[] { ("strings", Strings), ("slices", Slices) })
        {
            for (var i = 0; i < 3_000; i++) { work(); }
            var best = double.MaxValue;
            long bytes = 0;
            for (var round = 0; round < 9; round++)
            {
                var before = GC.GetAllocatedBytesForCurrentThread();
                var start = Stopwatch.GetTimestamp();
                for (var i = 0; i < count / 100; i++) { work(); }
                best = Math.Min(best, Stopwatch.GetElapsedTime(start).TotalNanoseconds / count);
                bytes = GC.GetAllocatedBytesForCurrentThread() - before;
            }
            Console.WriteLine($"{name}: {best:0} ns and {bytes / (double)count:0.0} bytes per command, {bytes / 1e6:0.0} MB for {count:N0}");
        }
        return Task.CompletedTask;
    }

    /// <summary>An argument that is kept after the pipe has got its memory back.</summary>
    public static async Task Stale()
    {
        var pipe = new Pipe();
        using var batch = new RequestBatch();
        ReadOnlyMemory<byte> kept = default;
        byte[] copy = [];
        foreach (var value in new[] { "hello", "HACKS" })
        {
            await pipe.Writer.WriteAsync(Command("SET", "greeting", value));
            var read = await pipe.Reader.ReadAsync();
            var buffer = read.Buffer;
            batch.Reset();
            CommandParser.TryParse(ref buffer, batch, out _);
            if (kept.IsEmpty) { kept = batch[0][2]; copy = batch[0][2].ToArray(); }
            Console.WriteLine($"after SET greeting {value}: the kept slice says {Encoding.UTF8.GetString(kept.Span)}, the copy says {Encoding.UTF8.GetString(copy)}");
            pipe.Reader.AdvanceTo(buffer.Start, buffer.End);
        }
    }

    /// <summary>The same command in one piece and with an argument across two segments.</summary>
    public static Task Split()
    {
        var bytes = Command("SET", "greeting", "hello");
        var at = Encoding.UTF8.GetString(bytes).IndexOf("hello", StringComparison.Ordinal) + 2;
        using var batch = new RequestBatch();
        foreach (var (name, seq) in new[] { ("one segment", new ReadOnlySequence<byte>(bytes)), ("cut inside hello", Segments(bytes.AsMemory(0, at), bytes.AsMemory(at))) })
        {
            double best = double.MaxValue;
            long allocated = 0;
            for (var round = 0; round < 12; round++)
            {
                var before = GC.GetAllocatedBytesForCurrentThread();
                var start = Stopwatch.GetTimestamp();
                for (var i = 0; i < 500_000; i++) { batch.Reset(); var s = seq; CommandParser.TryParse(ref s, batch, out _); }
                best = Math.Min(best, Stopwatch.GetElapsedTime(start).TotalNanoseconds / 500_000);
                allocated = GC.GetAllocatedBytesForCurrentThread() - before;
            }
            Console.WriteLine($"{name}: {best:0} ns, {allocated / 500_000.0:0.0} bytes, copied into the arena: {!batch.Arena.IsEmpty}");
        }
        return Task.CompletedTask;
    }

    /// <summary>A command that arrives in reads of 1 KB, parsed again from its start after each of them.</summary>
    public static Task Trickle()
    {
        const int read = 1024;
        foreach (var (name, bytes) in new[]
        {
            ("one value of 1 MB", Command("SET", "k", new string('x', 1_000_000))),
            ("1,000 small arguments", Command(["SADD", "s", .. Enumerable.Range(0, 1_000).Select(i => $"m{i:000000}")])),
            ("10,000 small arguments", Command(["SADD", "s", .. Enumerable.Range(0, 10_000).Select(i => $"m{i:000000}")])),
            ("100,000 small arguments", Command(["SADD", "s", .. Enumerable.Range(0, 100_000).Select(i => $"m{i:000000}")])),
        })
        {
            using var batch = new RequestBatch();
            for (var round = 0; round < 2; round++)
            {
                var start = Stopwatch.GetTimestamp();
                long seen = 0;
                var reads = 0;
                for (var have = read; ; have += read)
                {
                    batch.Reset();
                    var length = Math.Min(have, bytes.Length);
                    var buffer = new ReadOnlySequence<byte>(bytes, 0, length);
                    reads++;
                    var status = CommandParser.TryParse(ref buffer, batch, out _);
                    seen += length;
                    if (status == ParseStatus.Complete) { break; }
                }
                var trickled = Stopwatch.GetElapsedTime(start).TotalMilliseconds;
                batch.Reset();
                start = Stopwatch.GetTimestamp();
                var all = new ReadOnlySequence<byte>(bytes);
                CommandParser.TryParse(ref all, batch, out _);
                if (round == 1) { Console.WriteLine($"{name} ({bytes.Length:N0} bytes): in one piece {Stopwatch.GetElapsedTime(start).TotalMilliseconds:0.000} ms, in {reads:N0} reads {trickled:0.00} ms, the parser started over buffers of {seen / 1e6:0} MB in all"); }
            }
        }
        return Task.CompletedTask;
    }

    /// <summary>The same 100,000 GETs, one at a time and many per read.</summary>
    public static async Task Pipeline()
    {
        await using var server = await Server.Start();
        using var c = await server.Connect();
        await c.Send("SET", "k", "v");
        var get = Command("GET", "k");
        foreach (var many in new[] { 1, 16, 100 })
        {
            var bytes = Enumerable.Repeat(get, many).SelectMany(b => b).ToArray();
            var best = double.MaxValue;
            for (var round = 0; round < 4; round++)
            {
                var total = many == 1 ? 20_000 : 100_000 / many * many;
                var start = Stopwatch.GetTimestamp();
                for (var i = 0; i < total; i += many) { await c.Raw(bytes, many); }
                best = Math.Min(best, Stopwatch.GetElapsedTime(start).TotalMicroseconds / total);
            }
            Console.WriteLine($"{many} per write: {best:0.0} us per GET, {1e6 / best:N0} a second");
        }
    }
}
