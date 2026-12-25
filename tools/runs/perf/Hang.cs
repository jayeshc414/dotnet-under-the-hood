namespace PerfLab;

/// <summary>Two programs that stand still, for dotnet-stack and dotnet-dump.</summary>
static class Hang
{
    static readonly object Stock = new(), Account = new();
    /// <summary>One takes the stock and then wants the account, the other one the other way round.</summary>
    public static async Task LocksAsync()
    {
        var both = new Barrier(2); var a = new Thread(() => ShipOrder(both)) { Name = "ship" }; var b = new Thread(() => RefundOrder(both)) { Name = "refund" }; a.Start(); b.Start(); Console.WriteLine($"ready {Environment.ProcessId}"); await Task.Run(() => { a.Join(); b.Join(); });
    }
    static void ShipOrder(Barrier both) { lock (Stock) { both.SignalAndWait(); lock (Account) { Console.WriteLine("shipped"); } } }
    static void RefundOrder(Barrier both) { lock (Account) { both.SignalAndWait(); lock (Stock) { Console.WriteLine("refunded"); } } }

    static readonly Lock NewStock = new(), NewAccount = new();
    /// <summary>The same with the Lock type of .NET 9.</summary>
    public static async Task NewLocksAsync()
    {
        var both = new Barrier(2); var a = new Thread(() => { lock (NewStock) { both.SignalAndWait(); lock (NewAccount) { Console.WriteLine("shipped"); } } }); var b = new Thread(() => { lock (NewAccount) { both.SignalAndWait(); lock (NewStock) { Console.WriteLine("refunded"); } } });
        a.Start(); b.Start(); Console.WriteLine($"ready {Environment.ProcessId}"); await Task.Run(() => { a.Join(); b.Join(); });
    }

    static TaskCompletionSource<string>? _answer;
    /// <summary>Everybody waits for an answer that never comes, and no thread shows it.</summary>
    public static async Task ForgottenAsync()
    {
        var orders = Enumerable.Range(1, 200).Select(HandleOrderAsync).ToArray(); Console.WriteLine($"ready {Environment.ProcessId}"); await Task.WhenAll(orders);
    }
    static async Task HandleOrderAsync(int id) { await Task.Delay(1); await ReserveStockAsync(id); Console.WriteLine(id); }
    static async Task ReserveStockAsync(int id) { var answer = await WaitForWarehouseAsync(); Console.WriteLine($"{id} {answer}"); }
    static async Task<string> WaitForWarehouseAsync() { _answer ??= new(TaskCreationOptions.RunContinuationsAsynchronously); return await _answer.Task; }
}
