using System.Diagnostics;
using Lucene.Net.Analysis;
using Lucene.Net.Analysis.Core;
using Lucene.Net.Analysis.De;
using Lucene.Net.Analysis.En;
using Lucene.Net.Analysis.Standard;
using Lucene.Net.Analysis.TokenAttributes;
using Lucene.Net.Documents;
using Lucene.Net.Facet;
using Lucene.Net.Facet.SortedSet;
using Lucene.Net.Index;
using Lucene.Net.Search;
using Lucene.Net.Search.Similarities;
using Lucene.Net.Store;
using Lucene.Net.Util;
using Npgsql;
using NpgsqlTypes;

namespace NoSqlLab;

/// <summary>Search with Lucene.NET, the .NET sister of the library inside of Elasticsearch and Azure AI Search. A million made-up products.</summary>
static class Search
{
    const LuceneVersion V = LuceneVersion.LUCENE_48; const int Count = 1_000_000;
    static readonly string Folder = Path.Combine(Path.GetTempPath(), "uth-lucene");
    static readonly string[] Look = ["waterproof", "wooden", "black", "white", "folding", "adjustable", "small", "large", "vintage", "modern", "heavy", "light", "striped", "round", "quiet", "bright", "soft", "robust", "cheap", "elegant"];
    static readonly string[] Things = ["lamp", "chair", "table", "shelf", "sofa", "bed", "desk", "clamp", "mirror", "carpet", "curtain", "pillow", "blanket", "drawer", "cabinet", "stool", "bench", "clock", "vase", "candle", "kettle", "pan", "knife", "bucket", "ladder", "hammer", "tent", "backpack", "bottle", "torch"];
    static readonly string[] Of = ["oak", "steel", "glass", "cotton", "plastic", "bamboo", "leather", "aluminium", "wool", "ceramic"];
    static readonly string[] For = ["kitchen", "bathroom", "garden", "office", "bedroom", "balcony", "garage", "workshop", "campsite", "hallway"];
    static readonly string[] Does = ["reading", "cooking", "sleeping", "working", "gardening", "travelling", "playing", "painting", "cleaning", "storing things"];

    record Item(int Id, string Name, string Text, string Category, int Price);
    static Item Make(int i)
    {
        var r = new Random(i); string A(string[] from) => from[r.Next(from.Length)]; var thing = A(Things); var look = A(Look);
        var name = $"{char.ToUpper(look[0])}{look[1..]} {thing} {i % 1000}"; var text = $"This {A(Look)} {thing} made of {A(Of)} is good for {A(Does)} in the {A(For)}. " + (r.Next(4) == 0 ? $"It goes well with our {A(Look)} {A(Things)}s. " : "") + $"Easy to clean, delivered in {1 + r.Next(9)} days, with {1 + r.Next(5)} years of guarantee.";
        return new(i, name, text, thing, 5 + r.Next(500));
    }

    static Document ToDocument(Item x, FacetsConfig? facets = null)
    {
        var d = new Document { new Int32Field("id", x.Id, Field.Store.YES), new TextField("name", x.Name, Field.Store.YES), new TextField("text", x.Text, Field.Store.NO), new StringField("category", x.Category, Field.Store.YES), new Int32Field("price", x.Price, Field.Store.YES), new NumericDocValuesField("sort", x.Price) };
        if (facets is null) { return d; }
        d.Add(new SortedSetDocValuesFacetField("category", x.Category)); return facets.Build(d);
    }
    static IndexWriterConfig Config(Analyzer a) => new(V, a) { Similarity = new BM25Similarity(), RAMBufferSizeMB = 256, OpenMode = OpenMode.CREATE };
    static List<string> Terms(Analyzer a, string text) { using var s = a.GetTokenStream("x", text); var t = s.AddAttribute<ICharTermAttribute>(); s.Reset(); var all = new List<string>(); while (s.IncrementToken()) { all.Add(t.ToString()!); } s.End(); return all; }
    /// <summary>Every word has to be there, in the name (counts more) or in the text.</summary>
    static BooleanQuery All(Analyzer a, string text, float name = 3)
    {
        var q = new BooleanQuery();
        foreach (var t in Terms(a, text)) { q.Add(new BooleanQuery { { new TermQuery(new Term("name", t)) { Boost = name }, Occur.SHOULD }, { new TermQuery(new Term("text", t)), Occur.SHOULD } }, Occur.MUST); }
        return q;
    }
    static double Median(int n, Action ask) { for (var i = 0; i < n; i++) { ask(); } var ms = new double[n]; for (var i = 0; i < n; i++) { var t = Stopwatch.GetTimestamp(); ask(); ms[i] = Stopwatch.GetElapsedTime(t).TotalMilliseconds; } Array.Sort(ms); return ms[n / 2]; }
    static async Task<double> MedianAsync(int n, Func<Task> ask) { await ask(); var ms = new double[n]; for (var i = 0; i < n; i++) { var t = Stopwatch.GetTimestamp(); await ask(); ms[i] = Stopwatch.GetElapsedTime(t).TotalMilliseconds; } Array.Sort(ms); return ms[n / 2]; }

    static IndexSearcher Open() { if (!System.IO.Directory.Exists(Folder)) { Build(); } return new(DirectoryReader.Open(FSDirectory.Open(Folder))) { Similarity = new BM25Similarity() }; }
    static void Build()
    {
        var w = Stopwatch.StartNew(); using var writer = new IndexWriter(FSDirectory.Open(Folder), Config(new EnglishAnalyzer(V))); var facets = new FacetsConfig();
        Parallel.For(1, Count + 1, i => writer.AddDocument(ToDocument(Make(i), facets))); writer.ForceMerge(1); writer.Commit();
        Console.WriteLine($"Lucene: {Count:N0} products in {w.Elapsed.TotalSeconds:0} s, {System.IO.Directory.GetFiles(Folder).Sum(f => new FileInfo(f).Length) / 1e6:0} MB");
    }

    public static async Task IndexAsync()
    {
        if (System.IO.Directory.Exists(Folder)) { System.IO.Directory.Delete(Folder, true); }
        Build(); var s = Open(); var english = new EnglishAnalyzer(V);
        await using var db = NpgsqlDataSource.Create(Stores.Pg); await using var con = await db.OpenConnectionAsync(); async Task Do(string sql) { await using var c = new NpgsqlCommand(sql, con) { CommandTimeout = 600 }; await c.ExecuteNonQueryAsync(); }
        await Do("drop table if exists items; create table items(id int primary key, name text not null, text text not null, category text not null, price int not null)");
        await using (var copy = await con.BeginBinaryImportAsync("copy items from stdin (format binary)")) { for (var i = 1; i <= Count; i++) { var x = Make(i); await copy.StartRowAsync(); await copy.WriteAsync(x.Id); await copy.WriteAsync(x.Name); await copy.WriteAsync(x.Text); await copy.WriteAsync(x.Category); await copy.WriteAsync(x.Price); } await copy.CompleteAsync(); }
        await Do("vacuum analyze items");
        async Task Ask(string name, string sql, int times = 5) { long hits = 0; var ms = await MedianAsync(times, async () => { await using var c = new NpgsqlCommand(sql, con) { CommandTimeout = 300 }; hits = Convert.ToInt64(await c.ExecuteScalarAsync()); }); Console.WriteLine($"  {name,-52} {hits,9:N0} hits  {ms,8:0.0} ms"); }
        Console.WriteLine($"really a lamp: {Enumerable.Range(1, Count).Count(i => Make(i).Category == "lamp"):N0} of {Count:N0} products");
        await Ask("LIKE '%lamp%' in the name", "select count(*) from items where name ilike '%lamp%'"); await Ask("  … of these clamps", "select count(*) from items where name ilike '%lamp%' and category = 'clamp'");
        await Ask("LIKE '%lamps%' in the name", "select count(*) from items where name ilike '%lamps%'");
        await Ask("LIKE waterproof and lamp, name or text", "select count(*) from items where (name || ' ' || text) ilike '%waterproof%' and (name || ' ' || text) ilike '%lamp%'");
        var w = Stopwatch.StartNew(); await Do("alter table items add column words tsvector generated always as (setweight(to_tsvector('english', name), 'A') || to_tsvector('english', text)) stored; create index items_words on items using gin(words); analyze items"); Console.WriteLine($"PostgreSQL's full-text index built in {w.Elapsed.TotalSeconds:0} s");
        await Ask("PostgreSQL full text: waterproof lamps", "select count(*) from items where words @@ plainto_tsquery('english', 'waterproof lamps')");
        await Ask("  … with the ten best first", "select count(*) from (select id from items, plainto_tsquery('english', 'waterproof lamps') q where words @@ q order by ts_rank(words, q) desc limit 10) x");
        await Ask("  its index alone, in MB", "select pg_relation_size('items_words') / 1000000");
        foreach (var text in new[] { "waterproof lamps", "lamp", "waterproof bamboo lamp for reading on the balcony" }) { TopDocs? top = null; var q = All(english, text); var ms = Median(200, () => top = s.Search(q, 10)); Console.WriteLine($"  Lucene: {text,-44} {top!.TotalHits,9:N0} hits  {ms,8:0.00} ms, first: {s.Doc(top.ScoreDocs[0].Doc).Get("name")}"); }
        { TopDocs? top = null; var ms = Median(20, () => top = s.Search(new TermQuery(new Term("name", "lapm")), 10)); Console.WriteLine($"  Lucene: lapm (a slip)  {top!.TotalHits:N0} hits  {ms:0.00} ms"); var f = new FuzzyQuery(new Term("name", "lapm"), 1); ms = Median(50, () => top = s.Search(f, 10)); Console.WriteLine($"  Lucene: lapm, one slip allowed  {top!.TotalHits:N0} hits  {ms:0.00} ms, first: {s.Doc(top.ScoreDocs[0].Doc).Get("name")}"); }
        var terms = MultiFields.GetTerms(s.IndexReader, "text"); Console.WriteLine($"  different words in the text: {terms.Count:N0}; places kept for them: {terms.SumTotalTermFreq:N0}");
    }

    /// <summary>One slip allowed in each word. What does it find, and which words are that?</summary>
    public static void Slips()
    {
        var s = Open();
        foreach (var word in new[] { "lapm", "lamp", "clamp", "pan", "tent", "bed", "waterprof" })
        {
            var f = new FuzzyQuery(new Term("name", word), 1); TopDocs? top = null; var exact = s.Search(new TermQuery(new Term("name", word)), 1).TotalHits; var ms = Median(20, () => top = s.Search(f, 10));
            var words = new HashSet<Term>(); s.Rewrite(f).ExtractTerms(words); Console.WriteLine($"  {word,-10} exact {exact,7:N0} hits, one slip {top!.TotalHits,7:N0} in {ms:0.00} ms: {string.Join(", ", words.Select(w => w.Text).Order())}");
        }
    }

    public static void Words()
    {
        const string text = "The waterproof LAMPS: running-shoes aren't for children's rooms";
        foreach (var (name, a) in new (string, Analyzer)[] { ("split at spaces", new WhitespaceAnalyzer(V)), ("standard", new StandardAnalyzer(V)), ("english", new EnglishAnalyzer(V)) }) { Console.WriteLine($"  {name,-16} {string.Join(" | ", Terms(a, text))}"); }
        Console.WriteLine($"  german           {string.Join(" | ", Terms(new GermanAnalyzer(V), "Die wasserdichten Schreibtischlampen für Kinderzimmer"))};   Lampe: {Terms(new GermanAnalyzer(V), "Lampe")[0]}");
        foreach (var (index, ask) in new (Analyzer, Analyzer)[] { (new EnglishAnalyzer(V), new EnglishAnalyzer(V)), (new EnglishAnalyzer(V), new StandardAnalyzer(V)), (new StandardAnalyzer(V), new EnglishAnalyzer(V)), (new EnglishAnalyzer(V), new WhitespaceAnalyzer(V)) })
        {
            using var dir = new RAMDirectory(); using (var w = new IndexWriter(dir, Config(index))) { for (var i = 1; i <= 1_000; i++) { w.AddDocument([new TextField("name", Make(i).Name + (Make(i).Category is "lamp" ? " lamps running" : ""), Field.Store.NO)]); } }
            var s = new IndexSearcher(DirectoryReader.Open(dir)); int Hits(string q) { var b = new BooleanQuery(); foreach (var t in Terms(ask, q)) { b.Add(new TermQuery(new Term("name", t)), Occur.MUST); } return s.Search(b, 1).TotalHits; }
            Console.WriteLine($"  index {index.GetType().Name}, question {ask.GetType().Name}: Lamps {Hits("Lamps")}, running {Hits("running")}, runs {Hits("runs")}");
        }
    }

    public static void Score()
    {
        string[] names = ["Desk lamp", "Desk with two drawers, a shelf, a cable box and a small lamp", "Lamp lamp lamp lamp lamp lamp", "Desk chair", "Waterproof lamp"];
        using var dir = new RAMDirectory(); using (var w = new IndexWriter(dir, Config(new EnglishAnalyzer(V))))
        {
            foreach (var n in names) { w.AddDocument([new TextField("name", n, Field.Store.YES)]); }
            for (var i = 1; i <= 995; i++) { w.AddDocument([new TextField("name", i <= 295 ? $"Lamp model {i}" : i <= 340 ? $"Desk model {i}" : i <= 345 ? $"Waterproof box {i}" : $"Chair model {i}", Field.Store.YES)]); }
        }
        var s = new IndexSearcher(DirectoryReader.Open(dir)) { Similarity = new BM25Similarity() }; var a = new EnglishAnalyzer(V);
        foreach (var text in new[] { "desk lamp", "waterproof lamp" })
        {
            var q = new BooleanQuery(); foreach (var t in Terms(a, text)) { q.Add(new TermQuery(new Term("name", t)), Occur.SHOULD); }
            Console.WriteLine($"{text}: " + string.Join("; ", s.Search(q, 6).ScoreDocs.Select(d => $"{s.Doc(d.Doc).Get("name")} {d.Score:0.00}")));
            foreach (var n in Enumerable.Range(0, names.Length)) { var e = s.Explain(q, n); Console.WriteLine($"  {names[n],-62} {e.Value:0.00} = " + string.Join(" + ", Leaves(e).Select(x => $"{x:0.00}"))); }
            foreach (var t in Terms(a, text)) { Console.WriteLine($"  '{t}' is in {s.IndexReader.DocFreq(new Term("name", t))} of {s.IndexReader.NumDocs}, idf {Math.Log(1 + (s.IndexReader.NumDocs - s.IndexReader.DocFreq(new Term("name", t)) + .5) / (s.IndexReader.DocFreq(new Term("name", t)) + .5)):0.00}"); }
        }
        static IEnumerable<float> Leaves(Explanation e) => e.Description.StartsWith("weight(") ? [e.Value] : (e.GetDetails() ?? []).SelectMany(Leaves);
    }

    public static void Pages()
    {
        var s = Open(); var q = new TermQuery(new Term("text", "good")); Console.WriteLine($"{s.Search(q, 1).TotalHits:N0} hits");
        foreach (var from in new[] { 0, 1_000, 10_000, 100_000, 500_000 })
        {
            ScoreDoc? last = null; var bytes = 0L; var by = new Sort(new SortField("sort", SortFieldType.INT64), SortField.FIELD_DOC);
            var ms = Median(5, () => { var b = GC.GetAllocatedBytesForCurrentThread(); var top = s.Search(q, null, from + 10, by); last = top.ScoreDocs[from + 9]; bytes = GC.GetAllocatedBytesForCurrentThread() - b; });
            var after = Median(5, () => s.SearchAfter(last, q, null, 10, by)); Console.WriteLine($"  skip {from,7:N0}, take 10: {ms,7:0.0} ms, {bytes / 1e6,6:0.0} MB;   after the last one seen: {after:0.0} ms");
        }
    }

    public static void Facets()
    {
        var s = Open(); var english = new EnglishAnalyzer(V); var state = new DefaultSortedSetDocValuesReaderState(s.IndexReader);
        foreach (var text in new[] { "waterproof", "good" })
        {
            var q = All(english, text); TopDocs? top = null; var plain = Median(20, () => top = s.Search(q, 10)); FacetResult? f = null;
            var with = Median(20, () => { var c = new FacetsCollector(); FacetsCollector.Search(s, q, 10, c); f = new SortedSetDocValuesFacetCounts(state, c).GetTopChildren(5, "category"); });
            Console.WriteLine($"  {text}: {top!.TotalHits:N0} hits in {plain:0.0} ms, with counts {with:0.0} ms: " + string.Join(", ", f!.LabelValues.Select(l => $"{l.Label} {l.Value:0}")) + $"; lamps {s.Search(new BooleanQuery { { q, Occur.MUST }, { new TermQuery(new Term("category", "lamp")), Occur.MUST } }, 1).TotalHits}");
        }
        var filter = new BooleanQuery { { new TermQuery(new Term("text", "waterproof")), Occur.MUST }, { new TermQuery(new Term("category", "lamp")), Occur.MUST }, { NumericRangeQuery.NewInt32Range("price", 20, 50, true, true), Occur.MUST } }; TopDocs? cheap = null; var t = Median(20, () => cheap = s.Search(filter, 10)); Console.WriteLine($"  waterproof, category lamp, 20 to 50 euros: {cheap!.TotalHits:N0} hits in {t:0.0} ms");
    }

    /// <summary>When can a new product be found, and what does it cost to make each one visible at once?</summary>
    public static void Fresh()
    {
        const int n = 3_000; var folder = Path.Combine(Path.GetTempPath(), "uth-fresh"); var english = new EnglishAnalyzer(V);
        {
            using var dir = new RAMDirectory(); using var w = new IndexWriter(dir, Config(english)); w.Commit(); using var before = DirectoryReader.Open(w, true); int Hits(IndexReader r) => new IndexSearcher(r).Search(new TermQuery(new Term("name", "lamp")), 1).TotalHits;
            w.AddDocument([new TextField("name", "Desk lamp", Field.Store.NO)]); Console.WriteLine($"saved, asked at once: {Hits(before)} found"); using var after = DirectoryReader.OpenIfChanged(before, w, true); Console.WriteLine($"after a refresh: {Hits(after)} found");
        }
        foreach (var how in new[] { "commit after each", "refresh after each", "refresh once a second", "all at once" })
        {
            if (System.IO.Directory.Exists(folder)) { System.IO.Directory.Delete(folder, true); }
            using var dir = FSDirectory.Open(folder); using var w = new IndexWriter(dir, Config(english)); w.Commit(); var r = DirectoryReader.Open(w, true); var last = Stopwatch.StartNew(); var t = Stopwatch.StartNew(); var times = 0;
            void Refresh() { var newer = DirectoryReader.OpenIfChanged(r, w, true); if (newer is not null) { r.Dispose(); r = newer; } times++; }
            for (var i = 1; i <= n; i++) { w.AddDocument(ToDocument(Make(i))); if (how.StartsWith("commit")) { w.Commit(); times++; } else if (how == "refresh after each" || (how.Contains("second") && last.ElapsedMilliseconds > 1_000)) { Refresh(); last.Restart(); } }
            if (!how.StartsWith("commit")) { Refresh(); w.Commit(); }
            Console.WriteLine($"  {how,-22} {n:N0} products in {t.Elapsed.TotalSeconds:0.00} s ({t.Elapsed.TotalMilliseconds / n:0.000} ms each), made visible {times:N0} times"); r.Dispose();
        }
        System.IO.Directory.Delete(folder, true);
    }

    /// <summary>The index needs another analyzer. Emptied and filled again, or built next to it and swapped?</summary>
    public static async Task SwapAsync()
    {
        const int n = 200_000; IndexSearcher New(Analyzer a, Action<IndexWriter>? during = null) { var dir = new RAMDirectory(); using var w = new IndexWriter(dir, Config(a)); w.Commit(); during?.Invoke(w); Parallel.For(1, n + 1, new() { MaxDegreeOfParallelism = 2 }, i => w.AddDocument(ToDocument(Make(i)))); w.Commit(); return new(DirectoryReader.Open(dir)); }
        var old = New(new StandardAnalyzer(V)); var right = old.Search(new TermQuery(new Term("name", "lamp")), 1).TotalHits;
        foreach (var swap in new[] { false, true })
        {
            var live = old; int asked = 0, wrong = 0; var done = false; var w = Stopwatch.StartNew();
            var customers = Task.Run(async () => { while (!Volatile.Read(ref done)) { var hits = Volatile.Read(ref live).Search(new TermQuery(new Term("name", "lamp")), 1).TotalHits; asked++; if (hits < right) { wrong++; } await Task.Delay(10); } });
            var build = Task.Run(() => New(new EnglishAnalyzer(V), writer => { if (!swap) { _ = Task.Run(async () => { while (!Volatile.Read(ref done)) { try { Volatile.Write(ref live, new(writer.GetReader(false))); } catch (ObjectDisposedException) { return; } await Task.Delay(200); } }); } })); var fresh = await build; Volatile.Write(ref live, fresh); var took = w.Elapsed; await Task.Delay(300); Volatile.Write(ref done, true); await customers;
            Console.WriteLine($"  {(swap ? "built next to it, then swapped" : "emptied and filled again"),-32} {took.TotalSeconds:0.0} s, {asked} questions, {wrong} with missing products ({wrong * 100.0 / asked:0} %)");
        }
    }

    public static void Judge()
    {
        (int Id, string Name, string Text)[] shop =
        [
            (1, "Desk lamp Nora", "Bright light for reading and working."), (2, "Desk Oslo", "Oak table. Goes well with our desk lamp Nora, the desk lamp Lina and every other lamp."), (3, "Bedside lamp Lina", "Small, soft light for the night."), (4, "Garden torch", "Waterproof light for the terrace. Not a lamp for the desk."),
            (5, "Running shoes Swift", "For runners who run every day."), (6, "Children's running shoes", "Light shoes for small feet."), (7, "Shoe rack", "For ten pairs of running shoes, walking shoes and boots."), (8, "Waterproof jacket", "Keeps the rain out, for running and hiking."),
            (9, "Rain trousers", "Waterproof, to put on over shoes."), (10, "Tent Fjord", "Waterproof tent for two."), (11, "Camping lamp", "A lamp for the tent, waterproof."), (12, "Oven gloves", "For the kitchen."), (13, "Kitchen knife", "Sharp."), (14, "Knife block", "For the kitchen knife, the bread knife and three more knives."),
        ];
        (string Ask, int[] Right)[] judged = [("desk lamp", [1, 3]), ("running shoes", [5, 6]), ("waterproof jacket", [8, 9]), ("lamps for camping", [11]), ("kitchen knives", [13, 14]), ("tnet", [10])];
        foreach (var (name, a, boost, fuzzy) in new (string, Analyzer, float, bool)[] { ("plain words, all fields the same", new StandardAnalyzer(V), 1, false), ("english analyzer", new EnglishAnalyzer(V), 1, false), ("english, the name counts 4 times", new EnglishAnalyzer(V), 4, false), ("… and one slip allowed", new EnglishAnalyzer(V), 4, true) })
        {
            using var dir = new RAMDirectory(); using (var w = new IndexWriter(dir, Config(a))) { foreach (var x in shop) { w.AddDocument([new Int32Field("id", x.Id, Field.Store.YES), new TextField("name", x.Name, Field.Store.NO), new TextField("text", x.Text, Field.Store.NO)]); } }
            var s = new IndexSearcher(DirectoryReader.Open(dir)) { Similarity = new BM25Similarity() }; double sum = 0; var lines = new List<string>();
            foreach (var (ask, right) in judged)
            {
                var q = new BooleanQuery(); foreach (var t in Terms(a, ask)) { foreach (var (f, b) in new[] { ("name", boost), ("text", 1f) }) { q.Add(new TermQuery(new Term(f, t)) { Boost = b }, Occur.SHOULD); if (fuzzy && t.Length > 3) { q.Add(new FuzzyQuery(new Term(f, t), 1) { Boost = b * .5f }, Occur.SHOULD); } } }
                var got = s.Search(q, 3).ScoreDocs.Select(d => int.Parse(s.Doc(d.Doc).Get("id"))).ToArray(); double dcg = got.Select((id, i) => right.Contains(id) ? 1 / Math.Log2(i + 2) : 0).Sum(), best = right.Take(3).Select((_, i) => 1 / Math.Log2(i + 2)).Sum(); sum += dcg / best; lines.Add($"{ask}: {string.Join(",", got)} ({dcg / best:0.00})");
            }
            Console.WriteLine($"  {name,-36} NDCG@3 {sum / judged.Length:0.00}   {string.Join("  ", lines)}");
        }
    }
}
