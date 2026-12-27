using System.Net;
using System.Text.RegularExpressions;

/// <summary>A browser as small as possible: keeps cookies per server, follows redirects and sends forms that send themselves. Each hop is written down.</summary>
sealed partial class Browser(string agent = "browser")
{
    readonly HttpClient http = new(new SocketsHttpHandler { AllowAutoRedirect = false, UseCookies = false });
    public readonly Dictionary<string, Dictionary<string, string>> Cookies = []; public readonly List<string> Hops = [];
    [GeneratedRegex("<form method=\"post\" action=\"([^\"]+)\">(.*?)</form>", RegexOptions.Singleline)] private static partial Regex Form();
    [GeneratedRegex("name=\"([^\"]+)\" value=\"([^\"]*)\"")] private static partial Regex Field();

    public async Task<(HttpStatusCode Status, string Body)> Go(Uri url)
    {
        Hops.Clear(); HttpContent? post = null;
        while (true)
        {
            using var m = new HttpRequestMessage(post is null ? HttpMethod.Get : HttpMethod.Post, url) { Content = post }; m.Headers.UserAgent.ParseAdd(agent);
            var jar = Cookies.TryGetValue(url.Authority, out var j) ? j : Cookies[url.Authority] = []; if (jar.Count > 0) { m.Headers.TryAddWithoutValidation("Cookie", string.Join("; ", jar.Select(c => $"{c.Key}={c.Value}"))); }
            using var r = await http.SendAsync(m); Hops.Add($"{m.Method} {url.Authority}{url.AbsolutePath} -> {(int)r.StatusCode}"); post = null;
            foreach (var c in r.Headers.TryGetValues("Set-Cookie", out var set) ? set : []) { var kv = c.Split(';')[0].Split('=', 2); if (kv[1] == "" || c.Contains("expires=Thu, 01 Jan 1970")) { jar.Remove(kv[0]); } else { jar[kv[0]] = kv[1]; } }
            if (r.StatusCode is HttpStatusCode.Redirect or HttpStatusCode.SeeOther && r.Headers.Location is { } to) { url = new Uri(url, to); continue; }
            var body = await r.Content.ReadAsStringAsync();
            if (Form().Match(body) is { Success: true } f) { url = new Uri(url, WebUtility.HtmlDecode(f.Groups[1].Value)); post = new FormUrlEncodedContent(Field().Matches(f.Groups[2].Value).Select(x => KeyValuePair.Create(x.Groups[1].Value, WebUtility.HtmlDecode(x.Groups[2].Value)))); continue; }
            return (r.StatusCode, body);
        }
    }
}
