// The code under test.
namespace Flaky;

public static class InvoiceNumbers
{
    static int _last;                                                  // one counter for everything in the process
    public static void Reset() => _last = 0;
    public static int Next() => ++_last;
}

public sealed class InvoiceSequence                                    // the repaired version: whoever needs a counter gets one of their own
{
    int _last;
    public int Next() => Interlocked.Increment(ref _last);
}

public sealed class LoginCodes(TimeProvider? time = null)
{
    public (string Code, DateTimeOffset Expires) Create() { Thread.Sleep(60); return ("123456", (time ?? TimeProvider.System).GetUtcNow().AddMinutes(10)); }   // the sleep is the slow hash
}

/// <summary>Sends mails in the background, as a hosted service would.</summary>
public sealed class MailQueue
{
    public List<string> Sent { get; } = [];
    public void Enqueue(string to) => _ = Task.Run(async () => { await Task.Delay(Random.Shared.Next(20, 90)); lock (Sent) { Sent.Add(to); } });
}
