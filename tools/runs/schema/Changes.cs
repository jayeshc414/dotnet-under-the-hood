using Microsoft.Data.SqlClient;
using System.Diagnostics;

/// <summary>What does which change cost? A big table, and a neighbour who only wants a single row all the time.</summary>
static class Changes
{
    /// <summary>Reads and changes one row again and again, and remembers its longest wait.</summary>
    sealed class Neighbour : IAsyncDisposable
    {
        readonly CancellationTokenSource _stop = new(); readonly Task _reads, _writes; public double Read, Write;
        public Neighbour(string cs, string table) { _reads = LoopAsync(cs, $"SELECT Id FROM {table} WHERE Id = @id", ms => Read = Math.Max(Read, ms)); _writes = LoopAsync(cs, $"UPDATE {table} SET Status = 1 WHERE Id = @id", ms => Write = Math.Max(Write, ms)); }
        async Task LoopAsync(string cs, string sql, Action<double> took)
        {
            var dice = new Random(1); await using var c = new SqlConnection(cs); await c.OpenAsync();
            while (!_stop.IsCancellationRequested)
            {
                await using var cmd = new SqlCommand(sql, c) { CommandTimeout = 600 }; cmd.Parameters.AddWithValue("@id", dice.Next(1, 1_000_000)); var t = Stopwatch.StartNew();
                await cmd.ExecuteNonQueryAsync(); took(t.Elapsed.TotalMilliseconds); await Task.Delay(5);
            }
        }
        public async ValueTask DisposeAsync() { await _stop.CancelAsync(); await Task.WhenAll(_reads, _writes); }
    }

    public static async Task PricesAsync(int port)
    {
        const int rows = 5_000_000;
        var cs = await Db.FreshAsync("SchemaPrices", port); Console.WriteLine($"--- {await Db.OneAsync<string>(cs, "SELECT CONCAT(CONVERT(varchar(100), SERVERPROPERTY('Edition')), ', ', CONVERT(varchar(100), SERVERPROPERTY('ProductVersion')))")}");
        await Db.RunAsync(cs, $"""
                CREATE TABLE Orders (Id int NOT NULL, CustomerId int NOT NULL, Total decimal(10,2) NOT NULL, Status tinyint NOT NULL, Note nvarchar(100) NULL, Created datetime2 NOT NULL);
                INSERT Orders WITH (TABLOCK) SELECT value, value % 90000, value % 500, 0, CONCAT('Please leave it with the neighbours, no. ', value), DATEADD(second, value, '2024-01-01') FROM GENERATE_SERIES(1, {rows});
                ALTER TABLE Orders ADD CONSTRAINT PK_Orders PRIMARY KEY CLUSTERED (Id); CHECKPOINT;
            """);
        Console.WriteLine($"  {rows:N0} rows, {await Db.OneAsync<double>(cs, "SELECT SUM(used_page_count) * 8 / 1024.0 FROM sys.dm_db_partition_stats WHERE object_id = OBJECT_ID('Orders')"):N0} MB");
        Console.WriteLine($"  {"change",-58} {"takes",10} {"log",9} {"read waits",11} {"write waits",12}");
        foreach (var (what, sql) in new[]
        {
            ("(nothing, for one second)", "WAITFOR DELAY '00:00:01'"),
            ("new column, may be empty", "ALTER TABLE Orders ADD Channel tinyint NULL"),
            ("new column, NOT NULL DEFAULT 0", "ALTER TABLE Orders ADD Source tinyint NOT NULL CONSTRAINT DF_Source DEFAULT 0"),
            ("another name for a column", "EXEC sp_rename 'Orders.Channel', 'Origin', 'COLUMN'"),
            ("a longer text, 100 to 200", "ALTER TABLE Orders ALTER COLUMN Note nvarchar(200) NULL"),
            ("Note: NULL to NOT NULL", "ALTER TABLE Orders ALTER COLUMN Note nvarchar(200) NOT NULL"),
            ("a rule: Total >= 0", "ALTER TABLE Orders ADD CONSTRAINT CK_Total CHECK (Total >= 0)"),
            ("a rule only for new rows (NOCHECK)", "ALTER TABLE Orders WITH NOCHECK ADD CONSTRAINT CK_Status CHECK (Status < 9)"),
            ("an index", "CREATE INDEX IX_Customer ON Orders (CustomerId)"),
            ("an index, ONLINE = ON", "CREATE INDEX IX_Created ON Orders (Created) WITH (ONLINE = ON)"),
            ("Total: decimal(10,2) to decimal(19,4)", "ALTER TABLE Orders DROP CONSTRAINT CK_Total; ALTER TABLE Orders ALTER COLUMN Total decimal(19,4) NOT NULL"),
            ("a column goes", "ALTER TABLE Orders DROP COLUMN Origin"),
        })
        {
            var n = new Neighbour(cs, "Orders"); await Task.Delay(300); (n.Read, n.Write) = (0, 0); double took = 0, log = 0; string? error = null;
            await using (var c = new SqlConnection(cs))
            {
                await c.OpenAsync(); await using var t = (SqlTransaction)await c.BeginTransactionAsync();
                try
                {
                    var clock = Stopwatch.StartNew(); await using (var cmd = new SqlCommand(sql, c, t) { CommandTimeout = 900 }) await cmd.ExecuteNonQueryAsync(); took = clock.Elapsed.TotalMilliseconds;
                    await using (var cmd = new SqlCommand("SELECT SUM(database_transaction_log_bytes_used) FROM sys.dm_tran_database_transactions d JOIN sys.dm_tran_current_transaction t ON t.transaction_id = d.transaction_id WHERE database_id = DB_ID()", c, t)) log = Convert.ToDouble(await cmd.ExecuteScalarAsync() is var x and not DBNull ? x : 0) / 1024 / 1024;
                    await t.CommitAsync();
                }
                catch (SqlException e) { error = e.First(); }
            }
            await Task.Delay(100); await n.DisposeAsync();
            Console.WriteLine(error is null ? $"  {what,-58} {took,7:N0} ms {log,6:N0} MB {n.Read,8:N0} ms {n.Write,9:N0} ms" : $"  {what,-58} {error}"); await Db.RunAsync(cs, "CHECKPOINT");
        }
    }

    public static async Task FillAsync()
    {
        const int rows = 1_000_000, portion = 4_000;
        foreach (var (what, run) in new (string, Func<string, Action<int, double>, Task>)[]
        {
            ("one UPDATE for all", async (cs, took) => { var t = Stopwatch.StartNew(); await Db.RunAsync(cs, "UPDATE Customers SET DisplayName = Name"); took(1, t.Elapsed.TotalMilliseconds); }),
            ($"TOP ({portion}) WHERE DisplayName IS NULL, until nothing is left", async (cs, took) => { for (var i = 1; ; i++) { var t = Stopwatch.StartNew(); if (await Db.RunAsync(cs, $"UPDATE TOP ({portion}) Customers SET DisplayName = Name WHERE DisplayName IS NULL") == 0) return; took(i, t.Elapsed.TotalMilliseconds); } }),
            ($"{portion} keys at a time", async (cs, took) => { for (var i = 1; (i - 1) * portion < rows; i++) { var t = Stopwatch.StartNew(); await Db.RunAsync(cs, $"UPDATE Customers SET DisplayName = Name WHERE Id > {(i - 1) * portion} AND Id <= {i * portion} AND DisplayName IS NULL"); took(i, t.Elapsed.TotalMilliseconds); } }),
        })
        {
            var cs = await Db.FreshAsync("SchemaFill");
            await Db.RunAsync(cs, $"CREATE TABLE Customers (Id int NOT NULL, Name nvarchar(100) NOT NULL, Status tinyint NOT NULL, DisplayName nvarchar(100) NULL, Rest char(150) NOT NULL DEFAULT ''); INSERT Customers WITH (TABLOCK) (Id, Name, Status) SELECT value, CONCAT('Customer number ', value), 0 FROM GENERATE_SERIES(1, {rows}); ALTER TABLE Customers ADD PRIMARY KEY CLUSTERED (Id); CHECKPOINT;");
            SortedDictionary<int, double> times = []; var n = new Neighbour(cs, "Customers"); await Task.Delay(500); (n.Read, n.Write) = (0, 0); var clock = Stopwatch.StartNew();
            await run(cs, (i, ms) => times[i] = ms); var total = clock.Elapsed.TotalSeconds; await n.DisposeAsync(); var last = times.Keys.Last();
            Console.WriteLine($"  {what}: {total:0.0} s; longest wait of the neighbour: reading {n.Read:N0} ms, writing {n.Write:N0} ms; rows left: {await Db.OneAsync<int>(cs, "SELECT COUNT(*) FROM Customers WHERE DisplayName IS NULL")}");
            if (last > 1) Console.WriteLine($"    portion 1: {times[1]:0} ms, 2: {times[2]:0} ms, {last / 2}: {times[last / 2]:0} ms, {last}: {times[last]:0} ms");
        }
    }
}
