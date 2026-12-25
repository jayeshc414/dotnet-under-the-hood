using System.Net;
using System.Net.Security;
using System.Security.Cryptography.X509Certificates;
using Microsoft.AspNetCore.Server.Kestrel.Core;

namespace NetworkLab;

/// <summary>The other side of the line: an API over HTTP (5000) and HTTPS (5001, HTTP/1.1 to HTTP/3), and a name server (53).</summary>
static class Servers
{
    static int Fetched;
    public static async Task RunAsync(string[] args)
    {
        var builder = WebApplication.CreateBuilder(args);
        builder.Logging.SetMinimumLevel(LogLevel.Warning);
        var name = builder.Configuration["name"] ?? "api.lab"; var chain = new X509Certificate2Collection(Certificates.Between());
        builder.WebHost.ConfigureKestrel(o =>
        {
            o.ListenAnyIP(5000);
            if (builder.Configuration["tls"] == "on") { Tls.Configure(o); }
            o.ListenAnyIP(5001, l =>
            {
                l.Protocols = HttpProtocols.Http1AndHttp2AndHttp3;
                l.UseHttps(h => { h.ServerCertificate = Certificates.For(name); h.ServerCertificateChain = chain; });
            });
        });
        var app = builder.Build(); var old = true;
        app.Use(async (http, next) => { if (!old && http.Request.Path == "/who" && http.Connection.LocalIpAddress!.MapToIPv4().ToString() == "10.77.0.2") { http.Abort(); return; } await next(); });
        var zero = new byte[4_000_000];
        app.MapGet("/issuer.crt", () => { Interlocked.Increment(ref Fetched); return Results.Bytes(Certificates.Between().RawData, "application/pkix-cert"); });
        app.MapGet("/fetched", () => Fetched.ToString());
        app.MapGet("/", () => "ok");
        app.MapGet("/bytes/{n:int}", (int n) => Results.Bytes(new ReadOnlyMemory<byte>(zero, 0, n)));
        app.MapGet("/wait/{ms:int}", async (int ms) => { await Task.Delay(ms); return "ok"; });
        app.MapGet("/who", (HttpContext http) => http.Connection.LocalIpAddress!.MapToIPv4().ToString() == "10.77.0.2" ? "the old server" : "the new server");
        app.MapGet("/asked", () => { var all = NameServer.Asked.ToArray(); NameServer.Asked.Clear(); return all; });
        app.MapPost("/dns/{name}", (string name, string address, int seconds) => { NameServer.Records[name] = (address, seconds); });
        app.MapPost("/old", (bool on) => old = on);
        await app.StartAsync();
        if (app.Configuration["dns"] != "off") { _ = NameServer.RunAsync(IPAddress.Any); }
        Console.WriteLine("ready"); await app.WaitForShutdownAsync();
    }
}
