// The ASP.NET Core side of the lessons on full-stack web apps. run.js starts it and drives it with a browser.
using FullStack;

var builder = WebApplication.CreateBuilder(args);
builder.Logging.SetMinimumLevel(LogLevel.Warning);
builder.Logging.AddFilter("Microsoft.Hosting.Lifetime", LogLevel.Information);
builder.Services.AddProblemDetails();
Forms.AddServices(builder.Services);
SignIn.AddServices(builder.Services, builder.Configuration);

var app = builder.Build();
app.UseExceptionHandler();
app.UseStatusCodePages();
app.UseAuthentication();
app.UseAuthorization();
app.MapGet("/", () => Results.Content("<!doctype html><title>t</title><link rel=\"icon\" href=\"data:,\"><div id=\"app\"></div>", "text/html"));
Forms.Map(app);
SignIn.Map(app, once: app.Configuration["refresh"] != "each");
await SignIn.StartProviderAsync();
app.Run();
