// Why does the assistant give wrong answers, and which change helps? 60 questions of customers, 44 passages of a help page, a real search.
// The search is Lucene.NET with BM25. There is NO language model here: a stand-in reads what the search hands it, and it reads perfectly.
// So whatever is wrong here is wrong because of what was handed over. No real model can make up for that.
//   dotnet run -c Release                   the settings compared
//   dotnet run -c Release -- show           every question that goes wrong, and why
//   dotnet run -c Release -- ask "…"        what the search hands over for one question
using Lucene.Net.Analysis.En;
using Lucene.Net.Analysis.TokenAttributes;
using Lucene.Net.Documents;
using Lucene.Net.Index;
using Lucene.Net.Search;
using Lucene.Net.Search.Similarities;
using Lucene.Net.Store;
using Lucene.Net.Util;

const string DontKnow = "I don't know";
string[][] Read(string file) => [.. File.ReadLines(Path.Combine(AppContext.BaseDirectory, file)).Where(l => l.Length > 0 && l[0] != '#').Select(l => l.Split('|', StringSplitOptions.TrimEntries))];
var pages = Read("pages.txt").Select(p => new Passage(p[0], p[1], p[2], p[3], p[4])).ToArray();
var questions = Read("questions.txt").Select(q => new Question(q[0], q[1])).ToArray();
var valid = pages.GroupBy(p => p.Topic).ToDictionary(g => g.Key, g => g.MaxBy(p => p.From)!);              // the last one of a topic counts

var english = new EnglishAnalyzer(LuceneVersion.LUCENE_48);
var searcher = Index(p => $"{p.Title}. {p.Text}");

if (args is ["ask", var text])
{
    foreach (var hit in Search(text, 5, onlyValid: false)) Console.WriteLine($"  {hit.Score,7:0.0000}  {hit.Page.From}  {hit.Page.Title,-22} {hit.Page.Text}");
    return;
}

Setting[] settings =
[
    new("everything in the index, 3 hits", 3),
    new("10 hits instead of 3", 10),
    new("with the date: the newest counts", 3, Newest: true),
    new("only valid pages, 3 hits", 3, OnlyValid: true),
    new("  … and only if 20 % was found", 3, OnlyValid: true, AtLeast: .2),
    new("  … and only if 40 % was found", 3, OnlyValid: true, AtLeast: .4),
    new("  … and it may say \"I don't know\"", 3, OnlyValid: true, MayPass: true),
    new("  … and 10 hits", 10, OnlyValid: true, MayPass: true),
];

Console.WriteLine($"{questions.Length} questions, {questions.Count(q => q.Topic == "")} of them have no answer in the help pages. {pages.Length} passages, {pages.Length - valid.Count} are out of date\n");
Console.WriteLine($"  {"",-36}{"right",5}{"wrong",7}{"old page",11}{"other topic",13}{"passed on",11}");
foreach (var s in settings)
{
    var results = questions.Select(q => (q, a: Answer(q, s))).ToList();
    var wrong = results.Where(r => !Right(r.q, r.a) && r.a != DontKnow).ToList();
    var old = wrong.Count(r => pages.Any(p => p.Topic == r.q.Topic && p.Answer == r.a));
    Console.WriteLine($"  {s.Name,-36}{results.Count(r => Right(r.q, r.a)),5}{wrong.Count,7}{old,11}{wrong.Count - old,13}{results.Count(r => r.a == DontKnow && r.q.Topic != ""),11}");
    if (args is ["show"]) foreach (var (q, a) in results.Where(r => !Right(r.q, r.a))) Console.WriteLine($"      {q.Text,-62} → {a}   [{(q.Topic == "" ? DontKnow : valid[q.Topic].Answer)}]");
}

// customers say "shipping", the page says "delivery". So the first question of every topic goes onto its page. Which questions profit?
var pairs = questions.Where(q => q.Topic != "").GroupBy(q => q.Topic).Where(g => g.Count() == 2).ToList();
Question[][] sets = [[.. pairs.Select(g => g.First())], [.. pairs.Select(g => g.Last())]];
int RightOnes(Question[] some) => some.Count(q => Right(q, Answer(q, settings[^2])));
int[] without = [.. sets.Select(RightOnes)];
searcher = Index(p => $"{p.Title}. {p.Text} {questions.First(q => q.Topic == p.Topic).Text}");
Console.WriteLine($"\n  {$"customers' words on the pages, {pairs.Count} each",-44}{"before",7}{"after",7}");
Console.WriteLine($"  {"the questions the words were taken from",-44}{without[0],7}{RightOnes(sets[0]),7}");
Console.WriteLine($"  {"other questions about the same",-44}{without[1],7}{RightOnes(sets[1]),7}\n");
var clock = System.Diagnostics.Stopwatch.StartNew(); foreach (var q in questions) Search(q.Text, 3, onlyValid: true);
Console.WriteLine($"  {questions.Length} questions through the search: {clock.Elapsed.TotalMilliseconds:0.0} ms, without a model");

// what the assistant says. The stand-in finds the right place in what it's handed, always. But it can only know what's in there
string Answer(Question q, Setting s)
{
    var hits = Search(q.Text, s.Hits, s.OnlyValid);
    if (hits.Count == 0 || Found(q.Text, hits) < s.AtLeast) return DontKnow;
    var fitting = hits.Select(h => h.Page).Where(p => p.Topic == q.Topic).ToList();
    if (fitting.Count == 0) return s.MayPass ? DontKnow : hits[0].Page.Answer;                             // nothing fits? it answers all the same
    return (s.Newest ? fitting.MaxBy(p => p.From)! : fitting[0]).Answer;
}

bool Right(Question q, string answer) => answer == (q.Topic == "" ? DontKnow : valid[q.Topic].Answer);

List<Hit> Search(string question, int count, bool onlyValid)
{
    var query = new BooleanQuery();
    foreach (var word in Words(question)) query.Add(new TermQuery(new Term("text", word)), Occur.SHOULD);
    var filter = onlyValid ? new QueryWrapperFilter(new TermQuery(new Term("valid", "yes"))) : null;
    return [.. searcher.Search(query, filter, count).ScoreDocs.Select(h => new Hit(h.Score, pages[searcher.Doc(h.Doc).GetField("nr").GetInt32Value()!.Value]))];
}

// how much of the question is in the best hit? Rare words weigh more, as they do in BM25. Unlike the score, this can be compared between questions
double Found(string question, List<Hit> hits)
{
    if (hits.Count == 0) return 0;
    var page = Words($"{hits[0].Page.Title}. {hits[0].Page.Text}").ToHashSet(); var words = Words(question).Distinct().ToList();
    return words.Where(page.Contains).Sum(Weight) / words.Sum(Weight);
}
double Weight(string word) { var n = searcher.IndexReader.DocFreq(new Term("text", word)); return Math.Log(1 + (pages.Length - n + .5) / (n + .5)); }

// every passage, and whether it's still valid
IndexSearcher Index(Func<Passage, string> text)
{
    var folder = new RAMDirectory();
    using (var writer = new IndexWriter(folder, new IndexWriterConfig(LuceneVersion.LUCENE_48, english) { Similarity = new BM25Similarity() }))
        for (var i = 0; i < pages.Length; i++)
            writer.AddDocument([new StoredField("nr", i), new TextField("text", text(pages[i]), Field.Store.NO), new StringField("valid", valid[pages[i].Topic] == pages[i] ? "yes" : "no", Field.Store.NO)]);
    return new IndexSearcher(DirectoryReader.Open(folder)) { Similarity = new BM25Similarity() };
}

List<string> Words(string text)
{
    using var stream = english.GetTokenStream("text", text); var word = stream.AddAttribute<ICharTermAttribute>(); var words = new List<string>();
    stream.Reset(); while (stream.IncrementToken()) words.Add(word.ToString()!); stream.End();
    return words;
}

record Passage(string Topic, string From, string Answer, string Title, string Text);
record Question(string Topic, string Text);
record Hit(float Score, Passage Page);
record Setting(string Name, int Hits, bool OnlyValid = false, bool Newest = false, bool MayPass = false, double AtLeast = 0);
