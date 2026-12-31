using System.Net;
using System.Net.Sockets;
using System.Threading.Channels;
using System.Diagnostics;

/// <summary>A long line: passes on every byte, but later. WIRE="port host port ms" makes a way there and back that takes so many milliseconds longer.</summary>
static class Wire
{
    public static async Task Run()
    {
        var w = Environment.GetEnvironmentVariable("WIRE")!.Split(' '); var half = TimeSpan.FromMilliseconds(double.Parse(w[3]) / 2); var here = new TcpListener(IPAddress.Any, int.Parse(w[0])); here.Start(); Console.WriteLine($"port {w[0]}, {w[3]} ms to {w[1]}:{w[2]} and back");
        while (true)
        {
            var near = await here.AcceptTcpClientAsync(); _ = Task.Run(async () => { using (near) { using var far = new TcpClient { NoDelay = true }; near.NoDelay = true; await Later(half * 2); await far.ConnectAsync(w[1], int.Parse(w[2])); await Task.WhenAny(Pass(near, far, half), Pass(far, near, half)); } });   // connecting is a way there and back, too
        }
    }
    static async Task Pass(TcpClient from, TcpClient to, TimeSpan later)
    {
        var line = Channel.CreateUnbounded<(long At, byte[] Bytes)>(); var output = Task.Run(async () => { await foreach (var (at, bytes) in line.Reader.ReadAllAsync()) { await Later(later - Stopwatch.GetElapsedTime(at)); await to.GetStream().WriteAsync(bytes); } });
        var buffer = new byte[65536]; try { int n; while ((n = await from.GetStream().ReadAsync(buffer)) > 0) { line.Writer.TryWrite((Stopwatch.GetTimestamp(), buffer[..n])); } } catch (IOException) { } line.Writer.Complete(); try { await output; } catch (IOException) { }
    }
    /// <summary>Task.Delay only knows whole milliseconds and is always a little late, so the rest is waited for by looking at the clock.</summary>
    static async Task Later(TimeSpan t) { var from = Stopwatch.GetTimestamp(); if (t.TotalMilliseconds > 2.5) { await Task.Delay((int)(t.TotalMilliseconds - 1.5)); } while (Stopwatch.GetElapsedTime(from) < t) { Thread.SpinWait(50); } }
}
