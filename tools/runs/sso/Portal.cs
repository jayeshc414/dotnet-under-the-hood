using System.Security.Claims;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Authentication.OpenIdConnect;
using Microsoft.IdentityModel.Protocols.OpenIdConnect;

/// <summary>Our app: one cookie, and one way in for each customer.</summary>
static class Portal
{
    public static async Task<(WebApplication App, Uri Url)> Start(Dictionary<string, House> customers, Action<CookieAuthenticationOptions>? cookie = null, Action<OpenIdConnectOptions>? oidc = null, Action<WebApplication>? more = null, int port = 0)
    {
        var b = WebApplication.CreateSlimBuilder(); b.Logging.ClearProviders(); b.WebHost.UseUrls($"http://127.0.0.1:{port}");
        var auth = b.Services.AddAuthentication("cookie").AddCookie("cookie", o => { o.LoginPath = "/login"; o.Cookie.Name = "portal"; cookie?.Invoke(o); });
        foreach (var (domain, house) in customers)
        {
            auth.AddOpenIdConnect(domain, o =>
            {
                o.SignInScheme = "cookie"; o.Authority = house.Url.ToString(); o.ClientId = "portal"; o.ClientSecret = "s3cret-from-their-it"; o.ResponseType = OpenIdConnectResponseType.Code;
                o.CallbackPath = $"/signin/{domain}"; o.RequireHttpsMetadata = false; o.MapInboundClaims = false; o.TokenValidationParameters.NameClaimType = "name";
                o.Events.OnRemoteFailure = c => { c.HandleResponse(); c.Response.StatusCode = 401; return c.Response.WriteAsync($"sign-in failed: {c.Failure?.GetType().Name}: {c.Failure?.Message.Split('\n', '.')[0]}"); };
                oidc?.Invoke(o);
            });
        }
        b.Services.AddAuthorization(); b.WebHost.ConfigureKestrel(k => k.AddServerHeader = false);
        var app = b.Build(); app.UseAuthentication(); app.UseAuthorization();
        // Which house? The domain of the address decides.
        app.MapGet("/login", (string? email, string? returnUrl) => email is null ? Results.Text("Your e-mail address, please.", statusCode: 200)
            : customers.ContainsKey(email[(email.IndexOf('@') + 1)..]) ? Results.Challenge(new AuthenticationProperties { RedirectUri = returnUrl ?? "/orders" }, [email[(email.IndexOf('@') + 1)..]]) : Results.Text("We don't know this company.", statusCode: 404));
        app.MapGet("/orders", (ClaimsPrincipal p) => $"Hello {p.FindFirst("name")?.Value}. Issuer {p.FindFirst("iss")?.Value ?? p.FindFirst("sub")?.Issuer}, sub {p.FindFirst("sub")?.Value}, {p.FindFirst("email")?.Value}").RequireAuthorization();
        more?.Invoke(app); await app.StartAsync(); var url = new Uri(app.Urls.First() + "/");
        foreach (var (domain, house) in customers) { house.Redirects.Add($"{url}signin/{domain}"); }
        return (app, url);
    }
}
