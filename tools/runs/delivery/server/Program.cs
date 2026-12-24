// Serves the built page in three ways: --mode plain (UseStaticFiles), assets (MapStaticAssets), lasting (the same, and the
// bundler's fingerprinted files may be kept for a year). Unknown addresses get index.html, as single-page apps want it.
var builder = WebApplication.CreateBuilder(args);
builder.Logging.SetMinimumLevel(LogLevel.Warning).AddFilter("Microsoft.Hosting.Lifetime", LogLevel.Information);
var app = builder.Build();
var mode = app.Configuration["mode"] ?? "plain";

if (mode == "lasting")
{
    app.Use((context, next) =>
    {
        if (context.Request.Path.Value!.Contains("/assets/"))
        {
            context.Response.OnStarting(() => { if (context.Response.StatusCode is 200 or 304) { context.Response.Headers.CacheControl = "max-age=31536000, immutable"; } return Task.CompletedTask; });
        }
        return next(context);
    });
}
if (mode == "plain") { app.UseStaticFiles(); } else { app.MapStaticAssets(); }
// The fallback says nothing about caching on its own, not even with MapStaticAssets.
app.MapFallbackToFile("index.html", new StaticFileOptions { OnPrepareResponse = c => { if (mode == "lasting") { c.Context.Response.Headers.CacheControl = "no-cache"; } } });
app.Run();
