using System.Net;
using System.Security.Claims;
using System.Text.Encodings.Web;
using Microsoft.AspNetCore.Authentication;
using Microsoft.Extensions.Options;

namespace Owasp;

/// <summary>Starts a small web app on a free port. Whoever sends "X-User: nora" is signed in as Nora; that stands in for a real sign-in.</summary>
public static class Shop
{
    public static async Task<(WebApplication App, HttpClient Client)> StartAsync(Action<WebApplicationBuilder> services, Action<WebApplication> map, string environment = "Production", Action<ILoggingBuilder>? log = null)
    {
        var b = WebApplication.CreateBuilder(new WebApplicationOptions { EnvironmentName = environment });
        b.WebHost.UseKestrel(k => k.Listen(IPAddress.Loopback, 0));
        b.Logging.ClearProviders();
        log?.Invoke(b.Logging);
        b.Services.AddAuthentication("test").AddScheme<AuthenticationSchemeOptions, HeaderSignIn>("test", null);
        b.Services.AddAuthorizationBuilder().AddPolicy("admin", p => p.RequireRole("admin"));
        services(b);
        var app = b.Build();
        map(app);
        await app.StartAsync();
        return (app, new HttpClient(new HttpClientHandler { AllowAutoRedirect = false, UseProxy = false }) { BaseAddress = new Uri(app.Urls.First()) });
    }

    public static HttpRequestMessage As(string? user, HttpMethod method, string path, HttpContent? body = null)
    {
        var r = new HttpRequestMessage(method, path) { Content = body };
        if (user is not null) r.Headers.Add("X-User", user);
        return r;
    }
}

public class HeaderSignIn(IOptionsMonitor<AuthenticationSchemeOptions> o, ILoggerFactory l, UrlEncoder e) : AuthenticationHandler<AuthenticationSchemeOptions>(o, l, e)
{
    protected override Task<AuthenticateResult> HandleAuthenticateAsync()
    {
        if (Request.Headers["X-User"].ToString() is not { Length: > 0 } name) return Task.FromResult(AuthenticateResult.NoResult());
        List<Claim> claims = [new(ClaimTypes.Name, name)];
        if (name == "ada") claims.Add(new(ClaimTypes.Role, "admin"));
        return Task.FromResult(AuthenticateResult.Success(new(new(new ClaimsIdentity(claims, "test")), "test")));
    }
}
