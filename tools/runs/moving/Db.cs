using System.Data;
using System.Data.Common;
using Microsoft.Data.SqlClient;

/// <summary>Small helpers around SqlClient: a fresh database, a statement, a number, many rows.</summary>
static class Db
{
    public static string For(string database) => $"Server=localhost,14330;Database={database};User Id=sa;Password=Local_Only_9x!;TrustServerCertificate=true;Max Pool Size=200";
    public static readonly string Old = For("old"), New = For("new");

    public static async Task FreshAsync(string database)
    {
        await RunAsync(For("master"), $"IF DB_ID('{database}') IS NOT NULL BEGIN ALTER DATABASE [{database}] SET SINGLE_USER WITH ROLLBACK IMMEDIATE; DROP DATABASE [{database}]; END; CREATE DATABASE [{database}]; ALTER DATABASE [{database}] SET RECOVERY SIMPLE");
        SqlConnection.ClearAllPools();
    }
    public static async Task<int> RunAsync(string cs, string sql, params (string, object)[] args) { await using var c = new SqlConnection(cs); await c.OpenAsync(); return await RunAsync(c, null, sql, args); }
    public static async Task<int> RunAsync(SqlConnection c, SqlTransaction? t, string sql, params (string, object)[] args)
    {
        await using var cmd = new SqlCommand(sql, c, t) { CommandTimeout = 900 }; foreach (var (k, v) in args) { cmd.Parameters.AddWithValue(k, v); }
        return await cmd.ExecuteNonQueryAsync();
    }
    public static async Task<T> OneAsync<T>(string cs, string sql, params (string, object)[] args)
    {
        await using var c = new SqlConnection(cs); await c.OpenAsync(); await using var cmd = new SqlCommand(sql, c) { CommandTimeout = 900 }; foreach (var (k, v) in args) { cmd.Parameters.AddWithValue(k, v); }
        var x = await cmd.ExecuteScalarAsync(); return x is null or DBNull ? default! : (T)Convert.ChangeType(x, Nullable.GetUnderlyingType(typeof(T)) ?? typeof(T));
    }
    /// <summary>One row after the other, without holding all of them in memory.</summary>
    public static IEnumerable<object?[]> Rows(string cs, string sql)
    {
        using var c = new SqlConnection(cs); c.Open(); using var cmd = new SqlCommand(sql, c) { CommandTimeout = 900 }; using var r = cmd.ExecuteReader(CommandBehavior.SequentialAccess);
        while (r.Read()) { var v = new object?[r.FieldCount]; for (var i = 0; i < v.Length; i++) { v[i] = r.IsDBNull(i) ? null : r.GetValue(i); } yield return v; }
    }
    public static async Task BulkAsync(string cs, string table, IEnumerable<object?[]> rows, int batch = 50_000, SqlBulkCopyOptions options = SqlBulkCopyOptions.TableLock)
    {
        using var bulk = new SqlBulkCopy(cs, options) { DestinationTableName = table, BatchSize = batch, BulkCopyTimeout = 900, EnableStreaming = true };
        using var reader = new RowReader(rows); await bulk.WriteToServerAsync(reader);
    }
}

/// <summary>Makes something that SqlBulkCopy can read out of any list of rows.</summary>
sealed class RowReader(IEnumerable<object?[]> rows) : DbDataReader
{
    readonly IEnumerator<object?[]> all = rows.GetEnumerator(); object?[]? first; bool peeked;
    object?[] Peek() { if (!peeked) { peeked = true; first = all.MoveNext() ? all.Current : null; } return first ?? all.Current ?? []; }
    public override bool Read() { if (peeked && first is not null) { first = null; return true; } if (peeked) { return all.MoveNext(); } peeked = true; return all.MoveNext(); }
    public override int FieldCount => first?.Length ?? (peeked ? all.Current?.Length ?? 0 : Peek().Length);
    public override object GetValue(int i) => all.Current[i] ?? DBNull.Value;
    public override bool IsDBNull(int i) => all.Current[i] is null;
    public override string GetName(int i) => $"c{i}"; public override int GetOrdinal(string name) => int.Parse(name[1..]);
    public override bool HasRows => true; public override bool IsClosed => false; public override int Depth => 0; public override int RecordsAffected => -1;
    public override object this[int i] => GetValue(i); public override object this[string name] => GetValue(GetOrdinal(name));
    public override bool NextResult() => false; public override Type GetFieldType(int i) => typeof(object); public override string GetDataTypeName(int i) => "object";
    public override int GetValues(object[] v) { for (var i = 0; i < v.Length; i++) { v[i] = GetValue(i); } return v.Length; }
    public override System.Collections.IEnumerator GetEnumerator() => throw new NotSupportedException();
    public override bool GetBoolean(int i) => (bool)GetValue(i); public override byte GetByte(int i) => (byte)GetValue(i); public override char GetChar(int i) => (char)GetValue(i); public override DateTime GetDateTime(int i) => (DateTime)GetValue(i);
    public override decimal GetDecimal(int i) => (decimal)GetValue(i); public override double GetDouble(int i) => (double)GetValue(i); public override float GetFloat(int i) => (float)GetValue(i); public override Guid GetGuid(int i) => (Guid)GetValue(i);
    public override short GetInt16(int i) => (short)GetValue(i); public override int GetInt32(int i) => (int)GetValue(i); public override long GetInt64(int i) => (long)GetValue(i); public override string GetString(int i) => (string)GetValue(i);
    public override long GetBytes(int i, long o, byte[]? b, int bo, int l) => throw new NotSupportedException(); public override long GetChars(int i, long o, char[]? b, int bo, int l) => throw new NotSupportedException();
}
