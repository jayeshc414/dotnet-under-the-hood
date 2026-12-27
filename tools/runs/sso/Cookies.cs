using System.Diagnostics;
using System.Security.Claims;
using Microsoft.AspNetCore.Authentication.OpenIdConnect;

/// <summary>Everybody's groups in the cookie: how big does it get, and who's the first to say no?</summary>
static class Cookies
{
    public static async Task Run()
    {
        await using var a = await House.Start(new("a-17", "kim@wholesaler.example", "Kim")); var dir = Directory.CreateTempSubdirectory("nginx-").FullName; Process? nginx = null;
        try
        {
            foreach (var how in new[] { "all groups", "only the roles" })
            {
                var (app, url) = await Portal.Start(new() { ["wholesaler.example"] = a }, oidc: how == "all groups" ? null : o => o.Events.OnTokenValidated = c =>
                {
                    // Their groups end here. What's left is what our app knows: two roles, and who it is.
                    var id = (ClaimsIdentity)c.Principal!.Identity!; var map = new Dictionary<string, string> { [Group(0)] = "buyer", [Group(1)] = "approver" };
                    foreach (var g in id.FindAll("groups").ToList()) { if (map.TryGetValue(g.Value, out var role)) { id.AddClaim(new Claim("role", role)); } id.RemoveClaim(g); }
                    return Task.CompletedTask;
                });
                await using var _ = app; var front = 8089;
                File.WriteAllText($"{dir}/nginx.conf", $"daemon off; pid {dir}/pid; error_log {dir}/error.log; events {{ }} http {{ access_log off; client_body_temp_path {dir}/b; proxy_temp_path {dir}/p; fastcgi_temp_path {dir}/f; uwsgi_temp_path {dir}/u; scgi_temp_path {dir}/s; server {{ listen 127.0.0.1:{front}; location / {{ proxy_pass {url}; proxy_set_header Host $http_host; }} }} }}");
                nginx = Process.Start(new ProcessStartInfo("nginx", ["-c", $"{dir}/nginx.conf", "-e", $"{dir}/error.log"]))!; await Task.Delay(500); a.Redirects.Add($"http://127.0.0.1:{front}/signin/wholesaler.example");
                foreach (var n in how == "all groups" ? [0, 5, 10, 15, 20, 25, 50, 100, 150, 200, 400, 600] : new[] { 0, 200, 600 })
                {
                    a.AtTheDesk = new("a-17", "kim@wholesaler.example", "Kim", [.. Enumerable.Range(0, n).Select(Group)]);
                    var direct = new Browser(); var (s1, b1) = await direct.Go(new(url, "login?email=kim@wholesaler.example")); var jar = direct.Cookies[url.Authority].Where(c => c.Key.StartsWith("portal")).ToList();
                    var (s2, _) = await new Browser().Go(new($"http://127.0.0.1:{front}/login?email=kim@wholesaler.example"));
                    Console.WriteLine($"{how,-15} {n,3} groups: {jar.Count} cookies, {jar.Sum(c => c.Key.Length + c.Value.Length + 3),6:N0} bytes with each request; without a proxy: {(int)s1} {(b1.StartsWith("Hello") ? "in" : "")}, behind nginx: {(int)s2}");
                }
                if (how == "all groups")
                {
                    async Task<bool> In(int n, Uri at) { a.AtTheDesk = new("a-17", "kim@wholesaler.example", "Kim", [.. Enumerable.Range(0, n).Select(Group)]); return (await new Browser().Go(new(at, "login?email=kim@wholesaler.example"))).Body.StartsWith("Hello"); }
                    foreach (var (name, at) in new[] { ("behind nginx", new Uri($"http://127.0.0.1:{front}/")), ("without a proxy", url) })
                    {
                        int works = 0, fails = 400; while (fails - works > 1) { var n = (works + fails) / 2; if (await In(n, at)) { works = n; } else { fails = n; } }
                        Console.WriteLine($"{name}: {works} groups get in, {fails} don't");
                    }
                }
                nginx.Kill(entireProcessTree: true); await nginx.WaitForExitAsync(); nginx = null;
            }
            foreach (var l in File.ReadLines($"{dir}/error.log").Where(l => l.Contains("too big")).Take(1)) { Console.WriteLine($"nginx writes: {l[l.IndexOf("upstream")..].Split(", client")[0]}"); }
        }
        finally { nginx?.Kill(entireProcessTree: true); Directory.Delete(dir, true); }
    }
    static string Group(int i) => new Guid(i + 1, 17, 4711, [(byte)i, 2, 3, 4, 5, 6, 7, 8]).ToString();
}
