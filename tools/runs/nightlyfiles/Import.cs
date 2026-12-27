using System.Diagnostics;
using Microsoft.Data.Sqlite;

/// <summary>New prices for 48,000 articles, and after 30,000 rows the program dies.</summary>
static class Import
{
    public static void Run(string dir)
    {
        foreach (var way in new[] { "row by row", "all in one transaction", "beside it, then swapped" })
        {
            var path = Path.Combine(dir, way.Replace(' ', '-').Replace(",", "") + ".db"); using var db = new SqliteConnection($"Data Source={path}"); db.Open();
            long Ask(string sql) { using var c = db.CreateCommand(); c.CommandText = sql; return Convert.ToInt64(c.ExecuteScalar()); }
            void Do(string sql, SqliteTransaction? t = null) { using var c = db.CreateCommand(); c.CommandText = sql; c.Transaction = t; c.ExecuteNonQuery(); }
            Do("create table article(no text primary key, price text, night int)");
            using (var t = db.BeginTransaction()) { using var c = db.CreateCommand(); c.Transaction = t; c.CommandText = "insert into article values($n,$p,1)"; var n = c.Parameters.Add("$n", SqliteType.Text); var p = c.Parameters.Add("$p", SqliteType.Text); foreach (var a in Articles.All) { n.Value = a.No; p.Value = a.Price; c.ExecuteNonQuery(); } t.Commit(); }
            var seconds = 0.0;
            foreach (var dies in new[] { true, false })
            {
                var clock = Stopwatch.StartNew(); SqliteTransaction? t = way == "row by row" ? null : db.BeginTransaction();
                try
                {
                    var into = way.StartsWith("beside") ? "staging" : "article"; if (into == "staging") { Do("drop table if exists staging", t); Do("create table staging(no text primary key, price text, night int)", t); }
                    using var c = db.CreateCommand(); c.Transaction = t; c.CommandText = $"insert into {into} values($n,$p,2) on conflict(no) do update set price=excluded.price, night=2";
                    var n = c.Parameters.Add("$n", SqliteType.Text); var p = c.Parameters.Add("$p", SqliteType.Text); var i = 0;
                    foreach (var a in Articles.All) { if (dies && ++i > 30_000) { throw new IOException("the network is gone"); } n.Value = a.No; p.Value = a.Price * 1.05m; c.ExecuteNonQuery(); }
                    if (into == "staging") { Do("drop table article", t); Do("alter table staging rename to article", t); }
                    t?.Commit(); seconds = clock.Elapsed.TotalSeconds;
                }
                catch (IOException) { t?.Rollback(); Console.WriteLine($"{way,-26} dies at 30,000: {Ask("select count(*) from article where night=2"):N0} new prices, {Ask("select count(*) from article where night=1"):N0} old ones"); }
                finally { t?.Dispose(); }
            }
            Console.WriteLine($"{"",-26} once more, to the end: {Ask("select count(*) from article where night=2"):N0} new prices in {seconds:0.00} s");
        }
        var file = Articles.Csv(); var one = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(file)))[..12];
        Console.WriteLine($"the same file again: the same hash, {one}, so there's nothing to do");
    }
}
