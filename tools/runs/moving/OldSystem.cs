using System.Diagnostics;
using System.Globalization;
using System.Text;

/// <summary>One row of the old table CUST. Everything is made up. "Real" is what the old system doesn't know: which company it really is.</summary>
record Cust(int No, int Real, string Name1, string? Name2, string Street, string Zip, string City, string Ctry, string? Phone, string? Email, string? Created, short? Stat, string? Block, short Terms, string? Remark, DateTime Changed);

/// <summary>
/// An order system from 2009, after 17 years: 12,400 customers, 1.3 million orders with 4.9 million lines. The dirt in it is typical, and we know how much there is of it.
/// </summary>
static class OldSystem
{
    static readonly string[] People = [.. "Müller Schulte Petersen Brandt Köhler Jansen Weiß Hofmann Krüger Lindner Bauer Vogel Schröder Heinrichs Dierks Groß Kaiser Möller Ritter Engel Thiele Bergmann Pohl Sander Horn Busch Winkler Lorenz Franke Albers".Split(' '),
        .. from a in "Acker Alt Berg Birk Brun Buch Burg Dahl Dorn Eber Eich Erlen Falken Feld Gold Grün Haber Heid Hohen Kalten Kirch Klein Lang Lind Mittel Moor Neu Nieder Ober Rosen Roth Sand Schwarzen Stein Wald Wein Wies Ziegel".Split(' ') from b in "mann meier bauer berg hoff müller huber kamp rath stedt feld bach horst dorf haus stein wald brink lage au".Split(' ') select a + b];
    static readonly string[] First = "Jens Anke Karl Maria Uwe Birgit Heiko Silke Bernd Ute Torsten Petra Holger Ines Rolf Katrin Dirk Elke Lars Antje".Split(' ');
    static readonly string[] Trades = ["Landtechnik", "Landmaschinen", "Agrarservice", "Gartenbau", "Lohnunternehmen", "Schlepperhandel", "Hof", "Forsttechnik", "Melktechnik", "Biogas"];
    static readonly string[] Forms = ["GmbH", "KG", "e.K.", "GmbH & Co. KG", "OHG", ""];
    static readonly (string Zip, string City, string Ctry)[] Cities = [("01067", "Dresden", "DE"), ("04109", "Leipzig", "DE"), ("07743", "Jena", "DE"), ("06108", "Halle", "DE"), ("49074", "Osnabrück", "DE"), ("33602", "Bielefeld", "DE"), ("48143", "Münster", "DE"), ("97070", "Würzburg", "DE"), ("93047", "Regensburg", "DE"), ("24103", "Kiel", "DE"), ("18055", "Rostock", "DE"), ("39104", "Magdeburg", "DE"), ("99084", "Erfurt", "DE"), ("26122", "Oldenburg", "DE"), ("54290", "Trier", "DE"), ("87435", "Kempten", "DE"), ("94032", "Passau", "DE"), ("4020", "Linz", "AT"), ("5020", "Salzburg", "AT"), ("8400", "Winterthur", "CH"), ("7511 AB", "Enschede", "NL")];
    static readonly string[] Streets = ["Hauptstraße", "Dorfstraße", "Industriestraße", "Am Bahnhof", "Mühlenweg", "Lindenallee", "Gewerbepark", "Feldweg", "Kirchplatz", "Osterstraße"];
    static readonly string[] Germany = ["D", "D", "D", "D", "D", "D", "DE", "DE", "DE", "GER", "", "BRD", "Deutschland"];
    public const int Orders = 1_300_000;
    /// <summary>Tuesday. In the afternoon, the big load begins.</summary>
    public static readonly DateTime Today = new(2026, 5, 5);
    static string Trim(string s, int n) => s.Length <= n ? s : s[..n];
    static string NoUmlauts(string s) => s.Replace("ü", "ue").Replace("ö", "oe").Replace("ä", "ae").Replace("ß", "ss").Replace("Ü", "Ue").Replace("Ö", "Oe").Replace("Ä", "Ae");

    static List<Cust>? made;
    public static List<Cust> Customers => made ??= MakeCustomers();
    static List<Cust> MakeCustomers()
    {
        var r = new Random(2009); var all = new List<Cust>(); var no = 10_000; var real = 0;
        string Date(DateTime d, string f = "dd.MM.yyyy") => d.ToString(f, CultureInfo.InvariantCulture);
        while (all.Count < 11_640)
        {
            var (zip, city, ctry) = Cities[r.Next(100) < 88 ? r.Next(17) : 17 + r.Next(4)]; var person = People[r.Next(People.Length)]; var trade = Trades[r.Next(Trades.Length)]; var form = Forms[r.Next(Forms.Length)];
            var name = r.Next(20) switch { < 3 => $"{trade} {person} {form}", < 5 => $"{person} & Söhne {trade}", < 7 => $"{person} {trade} {form}", _ => $"{First[r.Next(First.Length)]} {person} {trade} {form}" };
            var year = 2009 + (int)(r.NextDouble() * r.NextDouble() * 17.3); var created = new DateTime(year, 1, 1).AddDays(r.Next(365)); if (created > Today) { created = Today.AddDays(-r.Next(90)); }
            var phone = r.Next(10) switch { 0 => null, 1 => $"0{r.Next(200, 9999)}/{r.Next(1000, 999999)}", 2 => $"+49 {r.Next(200, 9999)} {r.Next(1000, 999999)}", 3 => $"0{r.Next(200, 9999)}{r.Next(10000, 999999)}", 4 => $"0{r.Next(200, 9999)} - {r.Next(1000, 99999)}, 0171{r.Next(1000000, 9999999)}", _ => $"0{r.Next(200, 9999)} {r.Next(1000, 999999)}" };
            var mail = r.Next(100) switch { < 21 => null, < 23 => "x@x.de", < 24 => "keine", < 25 => $"info@{NoUmlauts(person).ToLowerInvariant()}{real}.example; buero@{NoUmlauts(person).ToLowerInvariant()}{real}.example", _ => $"info@{NoUmlauts(person).ToLowerInvariant()}{real}.example" };
            var when = r.Next(1000) switch { < 59 => "00.00.0000", < 92 => "", < 97 => Date(created, "dd.MM.yy"), 97 => Date(created.AddYears(80)), _ => Date(created) };
            if (all.Count is 9131 or 10_407) { when = "31.02.2010"; }
            short? stat = r.Next(1000) switch { < 21 => 2, < 80 => 9, < 83 => 3, 83 => null, _ => 1 };
            var block = r.Next(100) switch { < 2 => "X", 2 => "x", 3 => "J", < 30 => "N", < 60 => " ", _ => null };
            var terms = (short)(r.Next(100) switch { < 55 => 30, < 85 => 14, < 95 => 60, < 97 => 0, < 98 => 999, _ => 10 });
            var remark = r.Next(1000) switch { < 5 => "NUR VORKASSE!!!", < 40 => "Lieferung nur vormittags", < 52 => "bitte vorher anrufen", < 60 => $"alte Kd.-Nr. {r.Next(1000, 9999)}", _ => null };
            if (zip[0] == '0' && r.Next(100) < 11) { zip = zip[1..]; }                   // has been through Excel once
            var land = ctry == "DE" ? Germany[r.Next(Germany.Length)] : ctry == "AT" ? (r.Next(2) == 0 ? "A" : "AT") : ctry; if (ctry == "DE" && r.Next(300) == 0) { zip = $"D-{zip}"; }
            all.Add(new(no, real, Trim(name.Trim(), 40), null, $"{Streets[r.Next(Streets.Length)]} {r.Next(1, 140)}", zip, city, land.Length > 3 ? land[..3] : land, phone, mail, when, stat, block, terms, remark, created.AddDays(r.Next(900))));
            no += r.Next(1, 4); real++;
        }
        for (var i = 0; i < 14; i++) { all.Add(new(no++, real++, i % 2 == 0 ? "TEST" : "Test bitte nicht löschen", null, "Teststr. 1", "99999", "Testhausen", "D", null, "x@x.de", "01.01.2011", 1, null, 30, null, new(2011, 1, 1))); }
        // The same company once more: a new colleague hasn't found it, and has typed it in again.
        while (all.Count < 12_400)
        {
            var a = all[r.Next(11_640)]; var name = a.Name1;
            for (var k = 1 + r.Next(2); k > 0; k--)
            {
                name = r.Next(7) switch { 0 => NoUmlauts(name), 1 => name.Replace(" GmbH & Co. KG", "").Replace(" GmbH", "").Replace(" KG", ""), 2 => $"Fa. {name}", 3 => name.ToUpperInvariant(), 4 => Typo(name, r), 5 => name.Replace(" ", "  "), _ => name.Replace("&", "und") };
            }
            all.Add(a with { No = no, Name1 = Trim(name, 40), Street = r.Next(3) == 0 ? a.Street.Replace("straße", "str.") : r.Next(6) == 0 ? $"{Streets[r.Next(Streets.Length)]} {r.Next(1, 140)}" : a.Street, Phone = r.Next(3) == 0 ? null : a.Phone, Email = r.Next(5) < 2 ? null : a.Email, Created = Date(Today.AddDays(-r.Next(4000))), Remark = null });
            no += r.Next(1, 4);
        }
        return all;
    }
    static string Typo(string s, Random r) { if (s.Length < 6) { return s; } var i = r.Next(1, s.Length - 2); return r.Next(2) == 0 ? s[..i] + s[(i + 1)..] : s[..i] + s[i + 1] + s[i] + s[(i + 2)..]; }

    public const string Schema = """
        CREATE TABLE CUST(CNO int NOT NULL, NAME1 varchar(40), NAME2 varchar(40), STREET varchar(40), ZIP varchar(10), CITY varchar(40), CTRY varchar(3), PHONE varchar(40), EMAIL varchar(80), CREATED varchar(10), STAT smallint, BLOCK char(1), TERMS smallint, REMARK varchar(255), CHANGED datetime);
        CREATE TABLE ORDH(ONO int NOT NULL, CNO int, ODATE datetime, STAT smallint, TOTAL decimal(12,2), CUR char(3), TAKENBY varchar(10), CHANGED datetime);
        CREATE TABLE ORDP(ONO int NOT NULL, POS smallint NOT NULL, ANO varchar(12), QTY decimal(10,3), PRICE decimal(12,4), PER smallint, DISC decimal(5,2), AMOUNT decimal(12,2));
        """;

    public static async Task CreateAsync()
    {
        var w = Stopwatch.StartNew(); await Db.FreshAsync("old"); await Db.RunAsync(Db.Old, Schema);
        await Db.BulkAsync(Db.Old, "CUST", Customers.Select(c => new object?[] { c.No, c.Name1, c.Name2, c.Street, c.Zip, c.City, c.Ctry, c.Phone, c.Email, c.Created, c.Stat, c.Block, c.Terms, c.Remark, c.Changed }));
        var lines = new System.Collections.Concurrent.BlockingCollection<object?[]>(200_000);
        var second = Task.Run(() => Db.BulkAsync(Db.Old, "ORDP", lines.GetConsumingEnumerable()));
        await Db.BulkAsync(Db.Old, "ORDH", Heads(lines)); lines.CompleteAdding(); await second;
        // Somebody tidied up in 2013, by hand: 41 customers are gone, their orders aren't.
        await Db.RunAsync(Db.Old, "CREATE UNIQUE CLUSTERED INDEX pk_cust ON CUST(CNO); CREATE UNIQUE CLUSTERED INDEX pk_ordh ON ORDH(ONO); CREATE UNIQUE CLUSTERED INDEX pk_ordp ON ORDP(ONO, POS)");
        await Db.RunAsync(Db.Old, "DELETE FROM CUST WHERE CNO IN (SELECT TOP 41 CNO FROM CUST WHERE STAT = 9 ORDER BY CNO)");
        Console.WriteLine($"{await Db.OneAsync<int>(Db.Old, "SELECT count(*) FROM CUST"):N0} customers, {await Db.OneAsync<int>(Db.Old, "SELECT count(*) FROM ORDH"):N0} orders, {await Db.OneAsync<int>(Db.Old, "SELECT count(*) FROM ORDP"):N0} lines ({w.Elapsed.TotalSeconds:0} s)");
    }

    static IEnumerable<object?[]> Heads(System.Collections.Concurrent.BlockingCollection<object?[]> lines)
    {
        var r = new Random(17); var customers = Customers.Where(c => !c.Name1.StartsWith("TEST", StringComparison.OrdinalIgnoreCase)).Select(c => c.No).ToArray(); var by = new[] { "HK", "MB", "AS", "TL", "JW", "WEB" };
        var from = new DateTime(2009, 3, 2); var days = (Today - from).Days;
        for (var i = 0; i < Orders; i++)
        {
            var ono = 700_000 + i; DateTime date;
            if (i < 31_204) { date = new(2009, 3, 1); }                                   // taken over from an even older system: all on the same day
            else
            {
                var share = (i - 31_204.0) / (Orders - 31_204); date = from.AddDays((int)(days * Math.Pow(share, 0.8)));
                if (date.DayOfWeek == DayOfWeek.Sunday) { date = date.AddDays(1); }
                if (date >= new DateTime(2015, 3, 9) && date < new DateTime(2015, 3, 14)) { date = new(2015, 3, 16); }     // the server was broken; typed in again on Monday
                date = r.Next(100) < 4 ? date.AddMinutes(5) : date.AddMinutes(7 * 60 + r.Next(11 * 60));                     // big customers' orders come in by themselves, at 0:05
            }
            var customer = customers[(int)(customers.Length * Math.Pow(r.NextDouble(), 2.2))]; var cur = r.Next(1000) switch { < 8 => "CHF", < 11 => "", _ => "EUR" };
            var n = 1 + (int)(r.NextDouble() * r.NextDouble() * 12); decimal sum = 0;
            for (var p = 1; p <= n; p++)
            {
                var per = (short)(r.Next(100) < 18 ? 100 : 1); var price = Math.Round((decimal)(r.NextDouble() * r.NextDouble() * (per == 100 ? 60 : 400) + (per == 100 ? 1.5 : .8)), 2);
                var qty = per == 100 ? r.Next(1, 60) * 10 : r.Next(1, 12); var disc = r.Next(5) == 0 ? r.Next(1, 7) * 2.5m : 0m; var amount = Math.Round(qty * price / per * (1 - disc / 100), 2, MidpointRounding.AwayFromZero);
                lines.Add([ono, (short)(p * 10), $"AB-{10000 + r.Next(48_900)}", (decimal)qty, price, per, disc, amount]); sum += amount;
            }
            var who = by[r.Next(6)]; if (who is "HK" or "MB" && r.Next(100) < 12) { sum = Math.Round(sum * (1 - r.Next(3, 14) / 100m), 2, MidpointRounding.AwayFromZero); }     // a discount on the phone: the total is typed over
            short stat = (short)(r.Next(1000) switch { < 31 => 9, < 33 => 7, _ => date > Today.AddDays(-14) ? 2 : 5 });
            if (stat == 9 && r.Next(4) == 0) { sum = -sum; }                               // before 2012, a credit note was a cancelled order with a minus
            var changed = date.AddDays(r.Next(20)); yield return [ono, customer, date, stat, sum, cur, who, changed < Today ? changed : Today.AddMinutes(-r.Next(800))];
        }
    }
}
