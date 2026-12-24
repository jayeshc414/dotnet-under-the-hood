using System.Globalization;
using UnderTheHood.Models;

namespace UnderTheHood.Services;

/// <summary>The caching, messaging and service-call models.</summary>
public static partial class SimModels
{
    private static string Plural(long n, string one, string? many = null) => $"{Fmt(n)} {(n == 1 ? one : many ?? one + "s")}";

    private static int Whole(IReadOnlyDictionary<string, double> v, string id, double fallback) => (int)Math.Round(v.GetValueOrDefault(id, fallback));

    // ---------------------------------------------------------------- one hot key expires

    /// <summary>Queries for one hot key with nothing in the way: every request that arrives before the first load returns runs its own.</summary>
    public static int StampedeQueries(int requestsPerSecond, int loadMs) => Math.Max(1, (int)Math.Round(requestsPerSecond * loadMs / 1000.0));

    /// <summary>Queries when each server lets one caller load and the others wait for it, as HybridCache does.</summary>
    public static int CoalescedQueries(int requestsPerSecond, int loadMs, int servers) => Math.Min(servers, StampedeQueries(requestsPerSecond, loadMs));

    private static SimSpec CacheStampede(IReadOnlyDictionary<string, double> v)
    {
        var (rps, load, servers) = (Whole(v, "rps", 250), Whole(v, "load", 200), Whole(v, "servers", 4));
        var misses = StampedeQueries(rps, load);
        var hybrid = CoalescedQueries(rps, load, servers);
        const int MaxShown = 64;
        var shown = Math.Min(misses, MaxShown);
        var drawn = misses > MaxShown ? $" ({MaxShown} drawn)" : "";
        var spec = new SimSpec
        {
            Zones =
            [
                new SimZone { Id = "req", Icon = "user", Label = "Requests", Sub = "by server", Tone = "blue", CellW = 34, CellH = 34,
                              X = 20, Y = 70, W = 300, H = 500, TX = 10, TY = 80, TW = 580, TH = 250 },
                new SimZone { Id = "plain", Icon = "db", Label = "Database, behind cache-aside", Tone = "red", CellW = 34, CellH = 34,
                              X = 350, Y = 70, W = 630, H = 240, TX = 10, TY = 345, TW = 580, TH = 230 },
                new SimZone { Id = "hyb", Icon = "db", Label = "Database, behind HybridCache", Tone = "teal", CellW = 34, CellH = 34,
                              X = 350, Y = 330, W = 630, H = 240, TX = 10, TY = 590, TW = 580, TH = 220 },
            ],
            Counters =
            [
                new SimCounter { Id = "missed", Label = "Requests that missed", Value = "0" },
                new SimCounter { Id = "plain", Label = "Queries: cache-aside", Value = "0" },
                new SimCounter { Id = "hybrid", Label = "Queries: HybridCache", Value = "0" },
            ],
        };
        for (var i = 0; i < shown; i++)
        {
            var server = (i % servers + 1).ToString(CultureInfo.InvariantCulture);
            spec.Actors.Add(new SimActor { Id = $"r{i}", Kind = "token", Label = server, Tone = "blue" });
            spec.Actors.Add(new SimActor { Id = $"p{i}", Kind = "token", Label = server, Tone = "red" });
        }
        for (var i = 0; i < hybrid; i++)
        {
            spec.Actors.Add(new SimActor { Id = $"h{i}", Kind = "token", Label = (i + 1).ToString(CultureInfo.InvariantCulture), Tone = "teal" });
        }

        var first = new SimKey { Caption = $"A popular key has just expired. The first request misses and starts loading the value, which takes {Fmt(load)} ms.", Ms = 1900 };
        first.Set["r0"] = new SimState { In = "req", Slot = 0, State = "hot" };
        first.Counters["missed"] = "1";
        spec.Keys = [first];
        foreach (var part in new[] { 0.33, 0.66, 1.0 })
        {
            var (from, to) = (spec.Keys.Sum(k => k.Set.Count), Math.Max(1, (int)Math.Round(shown * part)));
            var arrived = Math.Max(1, (int)Math.Round(misses * part));
            var key = new SimKey
            {
                Caption = part < 1
                    ? $"{Fmt((long)Math.Round(load * part))} ms later the cache is still empty, so everyone who arrives misses too: {Fmt(arrived)} so far."
                    : $"By the time the value is back, {Plural(misses, "request has", "requests have")} missed{drawn}: {Fmt(rps)} a second × {Fmt(load)} ms.",
                Ms = part < 1 ? 1100 : 2000,
            };
            for (var i = from; i < to; i++) { key.Set[$"r{i}"] = new SimState { In = "req", Slot = i, State = "live" }; }
            key.Counters["missed"] = Fmt(arrived);
            key.Focus.Add("req");
            spec.Keys.Add(key);
        }
        var plain = new SimKey { Caption = $"Cache-aside: nobody knows about the others, so each one runs the query. {(misses == 1 ? "Only 1 query here: the key is quiet." : $"{Fmt(misses)} identical queries at once.")}", Ms = 2300 };
        for (var i = 0; i < shown; i++) { plain.Set[$"p{i}"] = new SimState { In = "plain", Slot = i, State = misses > 1 ? "hot" : "live" }; }
        plain.Counters["plain"] = Fmt(misses);
        plain.Tones["plain"] = misses > servers ? "risk" : misses > 1 ? "warn" : "ok";
        plain.Focus.Add("plain");
        var one = new SimKey { Caption = $"HybridCache: on each server the first caller runs the factory and the rest wait for its result. {Plural(hybrid, "query", "queries")} for {Plural(servers, "server")}.", Ms = 2600 };
        for (var i = 0; i < shown; i++) { one.Set[$"r{i}"] = new SimState { State = i < hybrid ? "hot" : "waiting" }; }
        for (var i = 0; i < hybrid; i++) { one.Set[$"h{i}"] = new SimState { In = "hyb", Slot = i, State = "hot" }; }
        one.Counters["hybrid"] = Fmt(hybrid);
        one.Tones["hybrid"] = "ok";
        one.Focus.Add("hyb");
        var done = new SimKey
        {
            Caption = misses <= servers
                ? "With so little traffic the two behave the same. Raise the requests or the load time and watch them part."
                : $"Everyone gets the same value. Traffic decides the first number; the number of servers decides the second: {Fmt(misses)} against {Fmt(hybrid)}.",
            Ms = 2600,
        };
        for (var i = 0; i < shown; i++) { done.Set[$"r{i}"] = new SimState { State = "live" }; }
        spec.Keys.AddRange([plain, one, done]);
        return spec;
    }

    // ---------------------------------------------------------------- many keys written together

    public const int JitterTtl = 600;

    /// <summary>
    /// The busiest second when <paramref name="keys"/> expire evenly over ±<paramref name="jitter"/> seconds: the average, plus the
    /// usual spread of random arrivals. With no jitter they all go in one second.
    /// </summary>
    public static int BusiestSecond(int keys, int jitter)
    {
        if (jitter <= 0) { return keys; }
        var mean = keys / (2.0 * jitter);
        return (int)Math.Round(Math.Min(keys, mean + Math.Sqrt(2 * Math.Log(2 * jitter) * mean)));
    }

    private static SimSpec TtlJitter(IReadOnlyDictionary<string, double> v)
    {
        var (keys, jitter) = (Whole(v, "keys", 10_000), Whole(v, "jitter", 60));
        const int Dots = 36;
        const double Base = 470, TallBase = 600;
        var perDot = keys / (double)Dots;
        var spec = new SimSpec
        {
            Zones =
            [
                new SimZone { Id = "time", Icon = "clock", Label = "When the keys expire", Sub = $"each dot is about {Fmt((long)Math.Round(perDot))} keys", Tone = "blue", CellW = 40, CellH = 40,
                              X = 20, Y = 70, W = 960, H = 440, TX = 10, TY = 80, TW = 580, TH = 570 },
            ],
            Counters =
            [
                new SimCounter { Id = "same", Label = "Busiest second, same TTL", Value = "…" },
                new SimCounter { Id = "spread", Label = $"Busiest second, ±{jitter} s jitter", Value = "…" },
            ],
        };
        foreach (var t in new[] { 480, 540, 600, 660, 720 })
        {
            spec.Actors.Add(new SimActor { Id = $"t{t}", Kind = "label", Label = $"{t} s", Tone = "slate", W = 70, H = 22, TW = 70, TH = 26 });
        }

        // Dots pile up like a histogram: 10-second columns on the wide canvas, 20-second columns on the phone.
        SimState At(int i, double second, Dictionary<int, int> wide, Dictionary<int, int> tall)
        {
            static (int Sub, int Row) Pile(Dictionary<int, int> piles, int bucket, int across)
            {
                var n = piles.GetValueOrDefault(bucket);
                piles[bucket] = n + 1;
                return (n % across, n / across);
            }
            var (wb, tb) = (Math.Clamp((int)((second - 480) / 10), 0, 23), Math.Clamp((int)((second - 480) / 20), 0, 11));
            var (ws, wr) = Pile(wide, wb, 3);
            var (ts, tr) = Pile(tall, tb, 2);
            return new SimState { X = 32 + (wb * 3 + ws + 0.5) * 13, Y = Base - 8 - wr * 14, TX = 24 + (tb * 2 + ts + 0.5) * 23, TY = TallBase - 12 - tr * 23 };
        }

        var axis = new SimKey { Caption = $"{Fmt(keys)} keys were loaded into the cache together, all with a {JitterTtl} s TTL.", Ms = 1900 };
        foreach (var t in new[] { 480, 540, 600, 660, 720 })
        {
            axis.Set[$"t{t}"] = new SimState { X = Math.Clamp(32 + (t - 480) / 240.0 * 936, 55, 945), Y = Base + 16, TX = Math.Clamp(24 + (t - 480) / 240.0 * 552, 48, 552), TY = TallBase + 22 };
        }
        var spike = new SimKey { Caption = $"Ten minutes later they all expire in the same second. If they are in use, that is {Fmt(keys)} queries at once: a self-made stampede.", Ms = 2600 };
        var (w, tl) = (new Dictionary<int, int>(), new Dictionary<int, int>());
        for (var i = 0; i < Dots; i++)
        {
            spec.Actors.Add(new SimActor { Id = $"d{i}", Kind = "token", Tone = "blue", W = 12, H = 12, TW = 21, TH = 21 });
            spike.Set[$"d{i}"] = At(i, JitterTtl, w, tl) with { State = "hot" };
        }
        spike.Counters["same"] = Fmt(keys);
        spike.Tones["same"] = "risk";

        var busiest = BusiestSecond(keys, jitter);
        var spread = new SimKey
        {
            Caption = jitter == 0
                ? "No jitter, so nothing changes. Move the jitter slider."
                : $"Now add a random ±{jitter} s to every TTL as it is written. The same {Fmt(keys)} expiries spread over {2 * jitter} seconds.",
            Ms = 2400,
        };
        (w, tl) = (new Dictionary<int, int>(), new Dictionary<int, int>());
        for (var i = 0; i < Dots; i++)
        {
            spread.Set[$"d{i}"] = At(i, JitterTtl - jitter + (i + 0.5) / Dots * 2 * jitter, w, tl) with { State = jitter == 0 ? "hot" : "live" };
        }
        spread.Counters["spread"] = (jitter == 0 ? "" : "about ") + Fmt(busiest);
        spread.Tones["spread"] = busiest > keys / 10 ? "warn" : "ok";
        var last = new SimKey
        {
            Caption = jitter == 0
                ? "Every key still goes in one second."
                : $"The database sees about {Fmt((long)Math.Round(keys / (2.0 * jitter)))} reloads a second on average and about {Fmt(busiest)} in the busiest one, instead of {Fmt(keys)}.",
            Ms = 2600,
        };
        spec.Keys = [axis, spike, spread, last];
        return spec;
    }

    // ---------------------------------------------------------------- one Kafka consumer group

    /// <summary>Messages one consumer handles per second with about 5 ms of work each. Measured on Kafka 4.1 (tools/runs/brokers, kafka).</summary>
    public const int PerConsumer = 188;

    /// <summary>How many partitions each member of the group owns: as even as possible, and nothing for members past the partition count.</summary>
    public static int[] GroupAssignment(int partitions, int consumers) =>
        Enumerable.Range(0, consumers).Select(c => partitions / consumers + (c < partitions % consumers ? 1 : 0)).ToArray();

    /// <summary>What the whole group can handle per second. Members without a partition add nothing.</summary>
    public static int GroupCapacity(int partitions, int consumers) => Math.Min(partitions, consumers) * PerConsumer;

    /// <summary>How fast each partition's lag grows when messages arrive evenly; a consumer shares its time between its partitions.</summary>
    public static double[] LagPerSecond(int partitions, int consumers, int incoming)
    {
        var lag = new double[partitions];
        var owned = GroupAssignment(partitions, consumers);
        for (var p = 0; p < partitions; p++)
        {
            lag[p] = Math.Max(0, incoming / (double)partitions - PerConsumer / (double)owned[p % consumers]);
        }
        return lag;
    }

    private static SimSpec ConsumerGroup(IReadOnlyDictionary<string, double> v)
    {
        var (partitions, consumers, incoming) = (Whole(v, "partitions", 3), Whole(v, "consumers", 4), Whole(v, "incoming", 700));
        var working = Math.Min(partitions, consumers);
        var capacity = GroupCapacity(partitions, consumers);
        var lag = LagPerSecond(partitions, consumers, incoming);
        var total = lag.Sum();
        string[] tones = ["blue", "violet", "teal", "amber", "green", "slate"];
        var spec = new SimSpec
        {
            Zones =
            [
                new SimZone { Id = "topic", Icon = "partitions", Label = "Topic", Sub = Plural(partitions, "partition"), Tone = "slate", Layout = "column", CellW = 280, CellH = 40, TCellW = 230,
                              X = 20, Y = 70, W = 300, H = 540, TX = 10, TY = 80, TW = 250, TH = 730 },
                new SimZone { Id = "group", Icon = "gear", Label = "Consumer group", Sub = Plural(consumers, "member"), Tone = "slate", Layout = "column", CellW = 340, CellH = 40, TCellW = 230,
                              X = 620, Y = 70, W = 360, H = 540, TX = 340, TY = 80, TW = 250, TH = 730 },
            ],
            Counters =
            [
                new SimCounter { Id = "busy", Label = "Consumers with work", Value = "0" },
                new SimCounter { Id = "cap", Label = "Handled per second", Value = "0" },
                new SimCounter { Id = "lag", Label = "Waiting after 1 minute", Value = "0" },
            ],
        };
        var start = new SimKey { Caption = $"{Fmt(incoming)} messages a second arrive, spread over {Plural(partitions, "partition")}. One consumer can handle {PerConsumer} a second.", Ms = 2000 };
        for (var p = 0; p < partitions; p++)
        {
            spec.Actors.Add(new SimActor { Id = $"p{p}", Kind = "object", Icon = "queue", Label = $"partition {p}", Tone = tones[p % consumers % tones.Length], W = 250, H = 34, TW = 220 });
            start.Set[$"p{p}"] = new SimState { In = "topic", Slot = p };
        }
        var join = new SimKey { Caption = $"{Plural(consumers, "consumer joins", "consumers join")} the group, and every partition is given to exactly one of them.", Ms = 2200 };
        for (var c = 0; c < consumers; c++)
        {
            spec.Actors.Add(new SimActor { Id = $"c{c}", Kind = "object", Icon = "gear", Label = $"consumer {c + 1}", Tone = c < partitions ? tones[c % tones.Length] : "slate", W = 250, H = 34, TW = 220 });
            join.Set[$"c{c}"] = new SimState { In = "group", Slot = c };
        }
        for (var p = 0; p < partitions; p++)
        {
            spec.Links.Add(new SimLink { Id = $"l{p}", From = $"p{p}", To = $"c{p % consumers}", Tone = tones[p % consumers % tones.Length] });
            join.Flow.Add($"l{p}");
        }
        join.Counters["busy"] = $"{working} of {consumers}";
        join.Tones["busy"] = working < consumers ? "warn" : "ok";

        var owned = GroupAssignment(partitions, consumers);
        var share = new SimKey { Ms = 2600 };
        if (consumers > partitions)
        {
            var idle = consumers - partitions;
            share.Caption = $"{(idle == 1 ? "One consumer gets" : $"{Fmt(idle)} consumers get")} nothing: a partition never has two readers in the same group. {(idle == 1 ? "It waits" : "They wait")} as a standby.";
            for (var c = partitions; c < consumers; c++) { share.Set[$"c{c}"] = new SimState { State = "waiting", Label = $"consumer {c + 1}: idle" }; }
        }
        else if (partitions % consumers != 0)
        {
            share.Caption = $"{Fmt(partitions)} doesn't divide evenly by {Fmt(consumers)}, so some consumers own {owned[0]} partitions and others {owned[^1]}. The busiest one decides when lag starts.";
        }
        else
        {
            share.Caption = $"An even split: {Plural(owned[0], "partition")} each.";
        }
        share.Flow.AddRange(Enumerable.Range(0, partitions).Select(p => $"l{p}"));

        var pace = new SimKey { Ms = 2800 };
        pace.Counters["cap"] = Fmt(Math.Min(incoming, capacity));
        pace.Flow.AddRange(Enumerable.Range(0, partitions).Select(p => $"l{p}"));
        if (total < 0.5)
        {
            pace.Caption = $"The group can handle {Fmt(capacity)} a second and {Fmt(incoming)} arrive, so it keeps up.";
            pace.Counters["lag"] = "0";
            pace.Tones["lag"] = "ok";
            pace.Tones["cap"] = "ok";
        }
        else
        {
            pace.Caption = capacity < incoming
                ? $"{Plural(working, "working consumer")} × {PerConsumer} = {Fmt(capacity)} a second, but {Fmt(incoming)} arrive. The lag grows by about {Fmt((long)Math.Round(total))} every second."
                : $"In total there is enough capacity, but the consumers with more partitions fall behind by about {Fmt((long)Math.Round(total))} every second.";
            pace.Counters["lag"] = Fmt((long)Math.Round(total * 60));
            pace.Tones["lag"] = "risk";
            pace.Tones["cap"] = "warn";
            for (var p = 0; p < partitions; p++)
            {
                if (lag[p] > 0.5) { pace.Set[$"p{p}"] = new SimState { State = "failed", Label = $"partition {p}: +{Fmt((long)Math.Round(lag[p]))}/s" }; }
            }
        }
        var advice = new SimKey
        {
            Caption = total < 0.5
                ? "Choose the partition count for the peak you expect: it is the most consumers this group can ever use."
                : consumers >= partitions
                    ? $"More consumers won't help: {Plural(partitions, "partition")} cap the group at {Fmt(partitions * PerConsumer)} a second. Add partitions, or make each message cheaper."
                    : "Add consumers, up to one per partition. Past that, only more partitions or cheaper messages help.",
            Ms = 2600,
        };
        spec.Keys = [start, join, share, pace, advice];
        return spec;
    }

    // ---------------------------------------------------------------- one call per item, or one call

    /// <summary>What one item costs the called service, in milliseconds. With 35 ms per call this fits the lesson's run: 205 ms for 5 calls, 65 ms for one batch.</summary>
    public const int PerItemMs = 6;

    public static (int InTurn, int Parallel, int Batched) CallTimes(int items, int perCallMs) =>
        (items * (perCallMs + PerItemMs), perCallMs + PerItemMs, perCallMs + items * PerItemMs);

    private static SimSpec ServiceCalls(IReadOnlyDictionary<string, double> v)
    {
        var (items, perCall) = (Whole(v, "items", 5), Whole(v, "percall", 35));
        var (inTurn, parallel, batched) = CallTimes(items, perCall);
        var (scale, tallScale) = (920.0 / inTurn, 548.0 / inTurn);
        var bar = Math.Min(24, 150.0 / items);
        var spec = new SimSpec
        {
            Zones =
            [
                new SimZone { Id = "turn", Icon = "refresh", Label = "One call per item, in turn", Sub = Plural(items, "request"), Tone = "red", X = 20, Y = 70, W = 960, H = 84, TX = 10, TY = 80, TW = 580, TH = 90 },
                new SimZone { Id = "par", Icon = "layers", Label = "One call per item, in parallel", Sub = Plural(items, "request"), Tone = "amber", X = 20, Y = 170, W = 960, H = 200, TX = 10, TY = 186, TW = 580, TH = 210 },
                new SimZone { Id = "batch", Icon = "box", Label = "One batched call", Sub = "1 request", Tone = "teal", X = 20, Y = 386, W = 960, H = 84, TX = 10, TY = 412, TW = 580, TH = 90 },
            ],
            Counters =
            [
                new SimCounter { Id = "turn", Label = "In turn", Value = "…" },
                new SimCounter { Id = "par", Label = "In parallel", Value = "…" },
                new SimCounter { Id = "batch", Label = "Batched", Value = "…" },
            ],
        };
        void Bar(SimKey key, string id, string tone, double fromMs, double ms, double y, double ty, double h, string label)
        {
            spec.Actors.Add(new SimActor { Id = id, Kind = "object", Label = ms * tallScale > 34 && h >= 16 ? label : "", Tone = tone, W = Math.Max(3, ms * scale - 3), H = h, TW = Math.Max(3, ms * tallScale - 3), TH = h });
            key.Set[id] = new SimState { X = 40 + (fromMs + ms / 2) * scale, Y = y, TX = 26 + (fromMs + ms / 2) * tallScale, TY = ty, State = "hot" };
        }

        var one = perCall + PerItemMs;
        var first = new SimKey { Caption = $"The cart has {Plural(items, "item")}. Every call to Stock costs {perCall} ms before it does anything, plus {PerItemMs} ms per item.", Ms = 2200 };
        Bar(first, "a0", "red", 0, one, 128, 138, 24, $"{one} ms");
        first.Focus.Add("turn");
        var rest = new SimKey { Caption = items == 1 ? $"One item, one call: {inTurn} ms." : $"One call per item, each waiting for the one before: {items} × {one} ms = {Fmt(inTurn)} ms.", Ms = 2200 };
        for (var i = 1; i < items; i++) { Bar(rest, $"a{i}", "red", i * one, one, 128, 138, 24, $"{one} ms"); }
        rest.Counters["turn"] = $"{Fmt(inTurn)} ms";
        rest.Tones["turn"] = items > 1 ? "risk" : "ok";
        rest.Focus.Add("turn");
        var par = new SimKey { Caption = items == 1 ? "In parallel is the same thing with one item." : $"Start them together with Task.WhenAll and you wait only for the slowest: {parallel} ms. Stock still has to answer {items} requests.", Ms = 2400 };
        for (var i = 0; i < items; i++) { Bar(par, $"b{i}", "amber", 0, one, 205 + bar / 2 + i * bar, 222 + bar / 2 + i * bar, Math.Max(4, bar - 3), $"{one} ms"); }
        par.Counters["par"] = $"{parallel} ms";
        par.Tones["par"] = "ok";
        par.Focus.Add("par");
        var bat = new SimKey { Caption = $"One batched call pays the {perCall} ms once: {perCall} + {items} × {PerItemMs} = {batched} ms, and Stock answers a single request.", Ms = 2400 };
        Bar(bat, "c0", "teal", 0, batched, 444, 470, 24, $"{batched} ms");
        bat.Counters["batch"] = $"{batched} ms";
        bat.Tones["batch"] = "ok";
        bat.Focus.Add("batch");
        var last = new SimKey
        {
            Caption = items == 1
                ? "With one item there is nothing to save. Add items, or make the network slower."
                : $"Calling in turn is {(inTurn / (double)batched).ToString("0.#", CultureInfo.InvariantCulture)} times slower than the batch here, and every service further down that does the same multiplies it again.",
            Ms = 2600,
        };
        spec.Keys = [first, rest, par, bat, last];
        return spec;
    }
}
