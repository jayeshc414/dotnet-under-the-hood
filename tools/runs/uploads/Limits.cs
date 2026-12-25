using System.Diagnostics;

namespace Uploads;

/// <summary>Nobody has changed a setting. Which size gets through, and what does the client get to see?</summary>
public static class Limits
{
    public static async Task RunAsync()
    {
        await using var s = await Running.StartAsync();
        foreach (var mb in new[] { 20, 29, 31, 60 })
            foreach (var (what, send) in Ways.All.Skip(1))
            {
                string seen;
                try { using var r = await send(s.Client, Ways.MakeFile(mb)); seen = ((int)r.StatusCode).ToString(); }
                catch (HttpRequestException e) { seen = $"no answer: {(e.InnerException ?? e).GetType().Name}: {(e.InnerException ?? e).Message}"; }
                Console.WriteLine($"  {mb} MB, {what}: {seen}");
            }
        // the same from a page in a browser
        using (var p = Process.Start(new ProcessStartInfo("node", [Path.Combine(AppContext.BaseDirectory, "open.js"), "send", s.Client.BaseAddress!.ToString()]) { RedirectStandardOutput = true })!) { Console.Write(await p.StandardOutput.ReadToEndAsync()); await p.WaitForExitAsync(); }
        // the size is known before the first byte arrives
        var ask = new HttpRequestMessage(HttpMethod.Put, "/files") { Content = new StreamContent(File.OpenRead(Ways.MakeFile(60))) }; ask.Headers.ExpectContinue = true;
        try { using var r = await s.Client.SendAsync(ask); Console.WriteLine($"  60 MB, the body is the file, Expect: 100-continue: {(int)r.StatusCode}"); } catch (HttpRequestException e) { Console.WriteLine($"  60 MB with Expect: {e.Message}"); }
    }
}
