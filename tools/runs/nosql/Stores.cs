using System.Diagnostics;
using System.Text.Json;
using Npgsql;
using NpgsqlTypes;
using StackExchange.Redis;

namespace NoSqlLab;

/// <summary>The same small shop in tables, as documents and in Redis. 50,000 customers, 200,000 orders, 600,000 lines.</summary>
static class Stores
{
    public const string Pg = "Host=localhost;Username=uth;Password=uth;Database=uth;Maximum Pool Size=20;Include Error Detail=true";
    const int Customers = 50_000, Orders = 200_000, Products = 20_000;
    static readonly string[] Categories = ["lamps", "chairs", "tables", "beds", "kitchen", "garden", "toys", "tools"];

    static async Task FillAsync(NpgsqlDataSource db)
    {
        async Task Do(string sql) { await using var c = db.CreateCommand(sql); c.CommandTimeout = 300; await c.ExecuteNonQueryAsync(); }
        await Do("drop table if exists lines, orders, products, customers, docs");
        await Do("create table customers(id int primary key, name text not null, city text not null); create table products(id int primary key, name text not null, category text not null); create table orders(id int primary key, customer_id int not null references customers, at date not null, status text not null); create table lines(order_id int not null references orders, no int not null, product_id int not null references products, quantity int not null, price numeric(10,2) not null, primary key(order_id, no)); create table docs(id int primary key, body jsonb not null)");
        await Do($"insert into customers select i, 'Customer ' || i, (array['Berlin','Paris','Pune','Oslo','Lisbon'])[1 + i % 5] from generate_series(1, {Customers}) i");
        await Do($"insert into products select i, 'Product ' || i, (array['{string.Join("','", Categories)}'])[1 + i % 8] from generate_series(1, {Products}) i");
        // a third of all orders belongs to a few big customers, as in real life
        await Do($"insert into orders select i, case when i % 3 = 0 then 1 + i % 60 else 1 + (i * 7919::bigint) % {Customers} end, date '2026-01-01' + i % 358, case when i % 20 = 0 then 'open' else 'sent' end from generate_series(1, {Orders}) i");
        await Do($"insert into lines select i, n, 1 + (i * 31::bigint + n * 977) % {Products}, 1 + (i + n) % 3, 5 + (i * n) % 200 from generate_series(1, {Orders}) i, generate_series(1, 3) n");
        await Do("create index on orders(customer_id); create index on orders(at)");
        await Do("insert into docs select o.id, jsonb_build_object('id', o.id, 'at', o.at, 'status', o.status, 'customer', jsonb_build_object('id', c.id, 'name', c.name, 'city', c.city), 'lines', (select jsonb_agg(jsonb_build_object('product', p.name, 'category', p.category, 'quantity', l.quantity, 'price', l.price) order by l.no) from lines l join products p on p.id = l.product_id where l.order_id = o.id)) from orders o join customers c on c.id = o.customer_id");
        await Do("create index on docs(((body->'customer'->>'id')::int))"); await Do("vacuum analyze");
    }

    const string Join = "select o.id, o.at, o.status, c.name, c.city, p.name, p.category, l.quantity, l.price from orders o join customers c on c.id = o.customer_id join lines l on l.order_id = o.id join products p on p.id = l.product_id where o.id = $1";

    /// <summary>Asks n times, one after the other, and says how long half of the answers took.</summary>
    static async Task<double> MedianAsync(int n, Func<int, Task> ask)
    {
        for (var i = 0; i < n / 5; i++) { await ask(1 + i * 7919 % Orders); }
        var ms = new double[n]; for (var i = 0; i < n; i++) { var t = Stopwatch.GetTimestamp(); await ask(1 + (int)(i * 104_729L % Orders)); ms[i] = Stopwatch.GetElapsedTime(t).TotalMilliseconds; }
        Array.Sort(ms); return ms[n / 2];
    }

    public static async Task RunAsync()
    {
        await using var db = NpgsqlDataSource.Create(Pg); var w = Stopwatch.StartNew(); await FillAsync(db); Console.WriteLine($"filled in {w.Elapsed.TotalSeconds:0} s");
        using var redis = await ConnectionMultiplexer.ConnectAsync("localhost:6390"); var kv = redis.GetDatabase();
        await using (var c = db.CreateCommand("select id, body::text from docs")) await using (var r = await c.ExecuteReaderAsync()) { var all = new List<Task>(); while (await r.ReadAsync()) { all.Add(kv.StringSetAsync($"order:{r.GetInt32(0)}", r.GetString(1))); if (all.Count == 5_000) { await Task.WhenAll(all); all.Clear(); } } await Task.WhenAll(all); }
        await using var con = await db.OpenConnectionAsync();
        await using var join = new NpgsqlCommand(Join, con) { Parameters = { new() { NpgsqlDbType = NpgsqlDbType.Integer } } }; await join.PrepareAsync();
        await using var doc = new NpgsqlCommand("select body from docs where id = $1", con) { Parameters = { new() { NpgsqlDbType = NpgsqlDbType.Integer } } }; await doc.PrepareAsync();
        Console.WriteLine("1. One whole order:");
        Console.WriteLine($"   four tables:  {await MedianAsync(5_000, async i => { join.Parameters[0].Value = i; await using var r = await join.ExecuteReaderAsync(); while (await r.ReadAsync()) { _ = r.GetString(5); } }):0.000} ms");
        Console.WriteLine($"   one document: {await MedianAsync(5_000, async i => { doc.Parameters[0].Value = i; _ = (string?)await doc.ExecuteScalarAsync(); }):0.000} ms");
        Console.WriteLine($"   Redis:        {await MedianAsync(5_000, async i => _ = (string?)await kv.StringGetAsync($"order:{i}")):0.000} ms");
        async Task Time(string name, string sql, int times = 5) { var all = new List<double>(); long rows = 0; for (var i = 0; i < times; i++) { var t = Stopwatch.GetTimestamp(); await using var c = new NpgsqlCommand(sql, con) { CommandTimeout = 300 }; rows = 0; await using (var r = await c.ExecuteReaderAsync()) { while (await r.ReadAsync()) { rows++; } if (r.RecordsAffected > 0) { rows = r.RecordsAffected; } } all.Add(Stopwatch.GetElapsedTime(t).TotalMilliseconds); } all.Sort(); Console.WriteLine($"   {name,-14}{all[times / 2]:0.0} ms, {rows} rows"); }
        Console.WriteLine("2. Revenue per category in November (nobody has thought of this question before):");
        await Time("tables:", "select p.category, sum(l.quantity * l.price) from orders o join lines l on l.order_id = o.id join products p on p.id = l.product_id where o.at between '2026-11-01' and '2026-11-30' group by 1");
        await Time("documents:", "select l->>'category', sum((l->>'quantity')::int * (l->>'price')::numeric) from docs, jsonb_array_elements(body->'lines') l where body->>'at' between '2026-11-01' and '2026-11-30' group by 1");
        { var t = Stopwatch.GetTimestamp(); var sums = new Dictionary<string, decimal>(); foreach (var chunk in Enumerable.Range(1, Orders).Chunk(1_000)) { foreach (var v in await kv.StringGetAsync([.. chunk.Select(i => (RedisKey)$"order:{i}")])) { using var d = JsonDocument.Parse((string)v!); if (string.CompareOrdinal(d.RootElement.GetProperty("at").GetString(), "2026-11-01") >= 0 && string.CompareOrdinal(d.RootElement.GetProperty("at").GetString(), "2026-11-30") <= 0) { foreach (var l in d.RootElement.GetProperty("lines").EnumerateArray()) { var k = l.GetProperty("category").GetString()!; sums[k] = sums.GetValueOrDefault(k) + l.GetProperty("quantity").GetInt32() * l.GetProperty("price").GetDecimal(); } } } } Console.WriteLine($"   {"Redis:",-14}{Stopwatch.GetElapsedTime(t).TotalMilliseconds:0.0} ms, {sums.Count} rows, after fetching all {Orders:N0} orders"); }
        Console.WriteLine("3. A big customer changes the name:");
        await Time("tables:", "update customers set name = name || '.' where id = 1", 3);
        await Time("documents:", "update docs set body = jsonb_set(body, '{customer,name}', '\"New name\"') where (body->'customer'->>'id')::int = 1", 3);
        Console.WriteLine("4. Save a new order with three lines:"); var next = 1_000_000;
        var write = await MedianAsync(1_000, async _ => { var id = next++; await using var t = await con.BeginTransactionAsync(); await using (var b = new NpgsqlBatch(con, t)) { b.BatchCommands.Add(new("insert into orders values ($1, 7, '2026-12-25', 'open')") { Parameters = { new() { Value = id } } }); for (var n = 1; n <= 3; n++) { b.BatchCommands.Add(new("insert into lines values ($1, $2, 5, 1, 9.99)") { Parameters = { new() { Value = id }, new() { Value = n } } }); } await b.ExecuteNonQueryAsync(); } await t.CommitAsync(); });
        var body = "{\"id\":0,\"at\":\"2026-12-25\",\"status\":\"open\",\"customer\":{\"id\":7,\"name\":\"Customer 7\",\"city\":\"Pune\"},\"lines\":[{\"product\":\"Product 5\",\"category\":\"garden\",\"quantity\":1,\"price\":9.99},{\"product\":\"Product 5\",\"category\":\"garden\",\"quantity\":1,\"price\":9.99},{\"product\":\"Product 5\",\"category\":\"garden\",\"quantity\":1,\"price\":9.99}]}";
        var one = await MedianAsync(1_000, async _ => { await using var c = new NpgsqlCommand("insert into docs values ($1, $2)", con) { Parameters = { new() { Value = next++ }, new() { Value = body, NpgsqlDbType = NpgsqlDbType.Jsonb } } }; await c.ExecuteNonQueryAsync(); });
        Console.WriteLine($"   tables:       {write:0.00} ms\n   document:     {one:0.00} ms");
        Console.WriteLine("5. How big is it?"); await using (var c = new NpgsqlCommand("select pg_total_relation_size('orders') + pg_total_relation_size('lines') + pg_total_relation_size('customers') + pg_total_relation_size('products'), pg_total_relation_size('docs')", con)) await using (var r = await c.ExecuteReaderAsync()) { await r.ReadAsync(); Console.WriteLine($"   tables: {r.GetInt64(0) / 1e6:0} MB, documents: {r.GetInt64(1) / 1e6:0} MB"); }
        Console.WriteLine("6. An order whose customer doesn't exist:");
        try { await using var c = new NpgsqlCommand("insert into orders values (3000000, 999999, '2026-12-25', 'open')", con); await c.ExecuteNonQueryAsync(); } catch (PostgresException e) { Console.WriteLine($"   tables: {e.SqlState} {e.ConstraintName}"); }
        await using (var c = new NpgsqlCommand("insert into docs values (3000000, '{\"custmer\":{\"id\":999999},\"lines\":\"none\"}')", con)) { Console.WriteLine($"   documents: {await c.ExecuteNonQueryAsync()} row saved, with a typing error in it"); }
    }

    /// <summary>Order first into PostgreSQL, then into the search. In one of a hundred cases the process dies in between.</summary>
    public static async Task TwiceAsync()
    {
        await using var db = NpgsqlDataSource.Create(Pg); using var redis = await ConnectionMultiplexer.ConnectAsync("localhost:6390,allowAdmin=true"); var search = redis.GetDatabase(1);
        async Task Do(string sql, params object[] p) { await using var c = db.CreateCommand(sql); foreach (var v in p) { c.Parameters.Add(new() { Value = v }); } await c.ExecuteNonQueryAsync(); }
        async Task<long> Missing() { await using var c = db.CreateCommand("select id from o2"); await using var r = await c.ExecuteReaderAsync(); var n = 0L; while (await r.ReadAsync()) { if (!await search.KeyExistsAsync($"o:{r.GetInt32(0)}")) { n++; } } return n; }
        foreach (var outbox in new[] { false, true })
        {
            await Do("drop table if exists o2, outbox; create table o2(id int primary key, total int); create table outbox(no bigserial primary key, id int)"); await redis.GetServer("localhost:6390").FlushDatabaseAsync(1); var random = new Random(7); var died = 0;
            for (var i = 1; i <= 5_000; i++)
            {
                var dies = random.Next(100) == 0; if (dies) { died++; }
                if (!outbox) { await Do("insert into o2 values ($1, $2)", i, i); if (!dies) { await search.StringSetAsync($"o:{i}", i); } }
                else { await using var con = await db.OpenConnectionAsync(); await using var t = await con.BeginTransactionAsync(); await using (var b = new NpgsqlBatch(con, t) { BatchCommands = { new("insert into o2 values ($1, $1)") { Parameters = { new() { Value = i } } }, new("insert into outbox(id) values ($1)") { Parameters = { new() { Value = i } } } } }) { await b.ExecuteNonQueryAsync(); } await t.CommitAsync(); }
            }
            if (outbox) { await using var c = db.CreateCommand("select id from outbox order by no"); await using var r = await c.ExecuteReaderAsync(); while (await r.ReadAsync()) { await search.StringSetAsync($"o:{r.GetInt32(0)}", 1); } }
            Console.WriteLine($"{(outbox ? "through an outbox" : "one after the other")}: 5,000 orders, {died} times something died in between, {await Missing()} orders can't be found by the search");
        }
    }
}
