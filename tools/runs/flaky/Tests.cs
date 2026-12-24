using Microsoft.Extensions.Time.Testing;
using Xunit;

namespace Flaky;

// ---------------------------------------------------------------- the suite as it is
[Trait("suite", "before")]
public class InvoiceTests
{
    [Fact] public async Task Numbers_go_up_by_one() { InvoiceNumbers.Reset(); await Task.Delay(Random.Shared.Next(8)); Assert.Equal(1, InvoiceNumbers.Next()); await Task.Delay(1); Assert.Equal(2, InvoiceNumbers.Next()); }
}

[Trait("suite", "before")]
public class CreditNoteTests                                          // another class: xUnit runs it at the same time, and the counter is static
{
    [Fact] public async Task Credit_note_takes_the_next_number() { await Task.Delay(Random.Shared.Next(400)); var first = InvoiceNumbers.Next(); Assert.Equal(first + 1, InvoiceNumbers.Next()); }
}

[Trait("suite", "before")]
public class LoginCodeTests
{
    [Fact] public void Code_expires_in_ten_minutes()
    {
        var expected = DateTimeOffset.UtcNow.AddMinutes(10).ToString("HH:mm:ss");
        Assert.Equal(expected, new LoginCodes().Create().Expires.ToString("HH:mm:ss"));   // wrong whenever the second changes in between
    }
}

[Trait("suite", "before")]
public class MailTests
{
    [Fact] public async Task Order_mail_is_sent()
    {
        var queue = new MailQueue(); queue.Enqueue("ana@example.com");
        await Task.Delay(100);                                         // "that's always enough"
        Assert.Contains("ana@example.com", queue.Sent);
    }
}

// ---------------------------------------------------------------- the same tests, repaired
[Trait("suite", "after")]
public class InvoiceTestsFixed                                         // each test makes its own counter, so they can still run at the same time
{
    [Fact] public async Task Numbers_go_up_by_one() { var numbers = new InvoiceSequence(); await Task.Delay(Random.Shared.Next(8)); Assert.Equal(1, numbers.Next()); await Task.Delay(1); Assert.Equal(2, numbers.Next()); }
}

[Trait("suite", "after")]
public class CreditNoteTestsFixed
{
    [Fact] public async Task Credit_note_takes_the_next_number() { var numbers = new InvoiceSequence(); await Task.Delay(Random.Shared.Next(400)); var first = numbers.Next(); Assert.Equal(first + 1, numbers.Next()); }
}

[Trait("suite", "after")]
public class LoginCodeTestsFixed
{
    [Fact] public void Code_expires_in_ten_minutes()
    {
        var time = new FakeTimeProvider(new DateTimeOffset(2026, 3, 1, 12, 0, 0, TimeSpan.Zero));
        Assert.Equal(time.GetUtcNow().AddMinutes(10), new LoginCodes(time).Create().Expires);
    }
}

[Trait("suite", "after")]
public class MailTestsFixed
{
    [Fact] public async Task Order_mail_is_sent()
    {
        var queue = new MailQueue(); queue.Enqueue("ana@example.com");
        for (var until = DateTime.UtcNow.AddSeconds(10); DateTime.UtcNow < until; await Task.Delay(10)) { lock (queue.Sent) { if (queue.Sent.Count > 0) { break; } } }   // wait for the event, with a generous limit
        Assert.Contains("ana@example.com", queue.Sent);
    }
}
