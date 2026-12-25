using System.Diagnostics;
using System.Threading.RateLimiting;
using Microsoft.AspNetCore.Identity;

namespace Owasp;

/// <summary>A07, Authentication Failures.</summary>
public static class Login
{
    /// <summary>Two addresses, one with an account. Both answers are "wrong address or password". How long do they take?</summary>
    public static async Task TimingAsync()
    {
        var (app, client) = await Shop.StartAsync(b =>
        {
            b.Services.AddSingleton<IUserStore<IdentityUser>, Users>();
            b.Services.AddIdentityCore<IdentityUser>(o => o.Lockout.AllowedForNewUsers = false).AddSignInManager();
        }, app =>
        {
            app.MapPost("/identity/{name}", async (string name, SignInManager<IdentityUser> m) => (await m.PasswordSignInAsync(name, "wrong", false, false)).Succeeded ? Results.Ok() : Results.Json("Wrong address or password.", statusCode: 401));
            var hasher = new PasswordHasher<IdentityUser>(); var nobody = new IdentityUser(); var dummy = hasher.HashPassword(nobody, Guid.NewGuid().ToString());
            app.MapPost("/same-work/{name}", async (string name, UserManager<IdentityUser> users) =>
            {
                var user = await users.FindByNameAsync(name);
                var ok = hasher.VerifyHashedPassword(user ?? nobody, user?.PasswordHash ?? dummy, "wrong") != PasswordVerificationResult.Failed;      // always the same work
                return user is not null && ok ? Results.Ok() : Results.Json("Wrong address or password.", statusCode: 401);
            });
        });
        await using (var s = app.Services.CreateAsyncScope()) await s.ServiceProvider.GetRequiredService<UserManager<IdentityUser>>().CreateAsync(new IdentityUser("nora"), "Correct-Horse-9");
        foreach (var path in new[] { "identity", "same-work" })
        {
            for (var i = 0; i < 20; i++) { await Once("nora"); await Once("nobody"); }
            var known = new List<double>(); var unknown = new List<double>();
            for (var i = 0; i < 60; i++) { known.Add(await Once("nora")); unknown.Add(await Once("nobody")); }
            Console.WriteLine($"  /{path}: with an account {Median(known):0.0} ms, without one {Median(unknown):0.0} ms (60 tries each, the slowest without: {unknown.Max():0.0}, the quickest with: {known.Min():0.0})");

            async Task<double> Once(string name) { var t = Stopwatch.GetTimestamp(); using var r = await client.PostAsync($"/{path}/{name}", null); if ((int)r.StatusCode != 401) throw new InvalidOperationException(r.StatusCode.ToString()); return Stopwatch.GetElapsedTime(t).TotalMilliseconds; }
        }
        await app.DisposeAsync();
        static double Median(List<double> x) { x.Sort(); return x[x.Count / 2]; }
    }

    /// <summary>1,000 tries in a minute. Which limit notices?</summary>
    public static async Task StuffingAsync()
    {
        foreach (var (what, address, account) in new (string, Func<int, string>, Func<int, string>)[]
        {
            ("one address, one account, 1,000 passwords", _ => "a", _ => "nora"),
            ("1,000 addresses, one account", i => $"a{i}", _ => "nora"),
            ("1,000 addresses, 1,000 accounts, one stolen password for each", i => $"a{i}", i => $"user{i}"),
        })
        {
            await using var perAddress = Limit(); await using var perAccount = Limit(); int a = 0, b = 0, rate = 0, failed = 0; var alarm = 0;
            for (var i = 0; i < 1000; i++)
            {
                if (perAddress.AttemptAcquire(address(i)).IsAcquired) a++;
                if (perAccount.AttemptAcquire(account(i)).IsAcquired) b++;
                if (i % 50 != 7) failed++;                                                        // 2 in 100 still use this password here
                rate++; if (alarm == 0 && rate >= 30 && failed > rate / 2) alarm = rate;
            }
            Console.WriteLine($"  {what}: a limit for each address lets {a:N0} through, one for each account {b:N0}; an alarm on \"more than half fail\" after {alarm} tries");
        }
        static PartitionedRateLimiter<string> Limit() => PartitionedRateLimiter.Create<string, string>(k => RateLimitPartition.GetFixedWindowLimiter(k, _ => new() { PermitLimit = 5, Window = TimeSpan.FromMinutes(1), AutoReplenishment = false }));
    }

    /// <summary>Just enough of a store for Identity to work with.</summary>
    class Users : IUserPasswordStore<IdentityUser>
    {
        static readonly Dictionary<string, IdentityUser> All = [];
        public Task<IdentityResult> CreateAsync(IdentityUser u, CancellationToken ct) { All[u.NormalizedUserName!] = u; return Task.FromResult(IdentityResult.Success); }
        public Task<IdentityUser?> FindByNameAsync(string name, CancellationToken ct) => Task.FromResult(All.GetValueOrDefault(name));
        public Task<IdentityUser?> FindByIdAsync(string id, CancellationToken ct) => Task.FromResult(All.Values.FirstOrDefault(u => u.Id == id));
        public Task<string?> GetPasswordHashAsync(IdentityUser u, CancellationToken ct) => Task.FromResult(u.PasswordHash);
        public Task<bool> HasPasswordAsync(IdentityUser u, CancellationToken ct) => Task.FromResult(u.PasswordHash is not null);
        public Task SetPasswordHashAsync(IdentityUser u, string? h, CancellationToken ct) { u.PasswordHash = h; return Task.CompletedTask; }
        public Task<string> GetUserIdAsync(IdentityUser u, CancellationToken ct) => Task.FromResult(u.Id);
        public Task<string?> GetUserNameAsync(IdentityUser u, CancellationToken ct) => Task.FromResult(u.UserName);
        public Task SetUserNameAsync(IdentityUser u, string? n, CancellationToken ct) { u.UserName = n; return Task.CompletedTask; }
        public Task<string?> GetNormalizedUserNameAsync(IdentityUser u, CancellationToken ct) => Task.FromResult(u.NormalizedUserName);
        public Task SetNormalizedUserNameAsync(IdentityUser u, string? n, CancellationToken ct) { u.NormalizedUserName = n; return Task.CompletedTask; }
        public Task<IdentityResult> UpdateAsync(IdentityUser u, CancellationToken ct) => Task.FromResult(IdentityResult.Success);
        public Task<IdentityResult> DeleteAsync(IdentityUser u, CancellationToken ct) => Task.FromResult(IdentityResult.Success);
        public void Dispose() { }
    }
}
