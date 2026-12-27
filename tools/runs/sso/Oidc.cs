using System.Diagnostics;
using System.Security.Claims;
using Microsoft.IdentityModel.Protocols;
using Microsoft.IdentityModel.Protocols.OpenIdConnect;

static class Oidc
{
    static string Short(string s, Dictionary<string, string> names) { foreach (var (k, v) in names) { s = s.Replace(k, v); } return s; }

    public static async Task Login()
    {
        await using var a = await House.Start(new("a-17", "kim@wholesaler.example", "Kim")); await using var b = await House.Start(new("b-3", "sam@dealer.example", "Sam"));
        var (app, url) = await Portal.Start(new() { ["wholesaler.example"] = a, ["dealer.example"] = b }); await using var _ = app;
        var names = new Dictionary<string, string> { [url.Authority] = "portal", [a.Url.Authority] = "login.wholesaler.example", [b.Url.Authority] = "login.dealer.example" };
        foreach (var mail in new[] { "kim@wholesaler.example", "sam@dealer.example", "pat@somewhere.example" })
        {
            var browser = new Browser(); await browser.Go(new(url, "orders")); var w = Stopwatch.StartNew(); var (status, body) = await browser.Go(new(url, $"login?email={mail}"));
            Console.WriteLine($"{mail}: {(int)status} after {browser.Hops.Count} hops, {w.ElapsedMilliseconds} ms: {Short(body, names)}"); foreach (var h in browser.Hops) { Console.WriteLine($"    {Short(h, names)}"); }
        }
        // The most frequent message on the first day.
        a.Redirects.Clear(); a.Redirects.Add("https://portal.example/signin-oidc"); var (s2, b2) = await new Browser().Go(new(url, "login?email=kim@wholesaler.example")); Console.WriteLine($"another redirect address registered over there: {(int)s2} {Short(b2, names)}");
    }

    /// <summary>The admin of house B creates an account with the address of house A's boss. Who's that for us?</summary>
    public static async Task Boss()
    {
        await using var a = await House.Start(new("a-1", "boss@wholesaler.example", "The real boss")); await using var b = await House.Start(new("b-9", "boss@wholesaler.example", "Somebody at the dealer's"));
        foreach (var how in new[] { "e-mail", "issuer and sub" })
        {
            var people = new Dictionary<string, string>(); // our table of people: key -> what they may see
            string Key(ClaimsPrincipal p) => how == "e-mail" ? p.FindFirst("email")!.Value : $"{p.FindFirst("sub")!.Issuer} {p.FindFirst("sub")!.Value}";
            var (app, url) = await Portal.Start(new() { ["wholesaler.example"] = a, ["dealer.example"] = b }, more: x => x.MapGet("/whoami", (ClaimsPrincipal p) => people.TryGetValue(Key(p), out var may) ? may : "nobody we know").RequireAuthorization()); await using var _ = app;
            people[how == "e-mail" ? "boss@wholesaler.example" : $"{a.Url} a-1"] = "all orders of the wholesaler";
            var real = new Browser(); await real.Go(new(url, "login?email=boss@wholesaler.example")); var other = new Browser(); await other.Go(new(url, "login?email=x@dealer.example"));
            Console.WriteLine($"found by {how,-15} from the wholesaler's house: {(await real.Go(new(url, "whoami"))).Body,-30} from the dealer's house: {(await other.Go(new(url, "whoami"))).Body}");
        }
    }

    /// <summary>The house changes the key with which it signs. Real handler, real metadata.</summary>
    public static async Task Rotate()
    {
        Console.WriteLine($"defaults of the ConfigurationManager: looks again every {ConfigurationManager<OpenIdConnectConfiguration>.DefaultAutomaticRefreshInterval}, and when asked, at most every {ConfigurationManager<OpenIdConnectConfiguration>.DefaultRefreshInterval}");
        async Task<string> Try(Uri url, int n) { var l = new List<string>(); for (var i = 0; i < n; i++) { var (s, b) = await new Browser().Go(new(url, "login?email=kim@wholesaler.example")); l.Add(b.StartsWith("Hello") ? "in" : b.Split(':')[1].Trim().Replace("AuthenticationFailureException", "failed")); await Task.Delay(300); } return string.Join(", ", l); }
        foreach (var how in new[] { "from one minute to the next", "announced: the new key is published first", "a fixed key in our settings" })
        {
            await using var a = await House.Start(new("a-17", "kim@wholesaler.example", "Kim")); var pinned = a.Signing;
            if (how.StartsWith("announced")) { a.Published.Add(House.NewKey()); }
            var (app, url) = await Portal.Start(new() { ["wholesaler.example"] = a }, oidc: o => { if (how.StartsWith("a fixed")) { o.Configuration = new() { Issuer = a.Url.ToString(), AuthorizationEndpoint = $"{a.Url}authorize", TokenEndpoint = $"{a.Url}token" }; o.Configuration.SigningKeys.Add(pinned); } }); await using var _ = app;
            var before = await Try(url, 2); if (!how.StartsWith("announced")) { a.Published = [House.NewKey()]; }
            a.Signing = a.Published[^1]; var looks = a.Looks; var after = await Try(url, 6);
            Console.WriteLine($"{how,-42} before: {before}; after: {after}   (looked at their metadata {a.Looks - looks} times)");
            if (how.StartsWith("from one")) { a.Published = [House.NewKey()]; a.Signing = a.Published[^1]; Console.WriteLine($"{"… and once more right afterwards",-42} after: {await Try(url, 6)}"); }
        }
    }
}
