// "The app is Contributor, and still it gets a 403." The app side is real: Azure.Storage.Blobs with a ManagedIdentityCredential.
// The two others are stand-ins on this machine: the endpoint that hands out tokens (like App Service does), and a storage
// account that checks the rights with the definitions of Azure's built-in roles.
//   dotnet run -c Release
using System.Net;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using System.Text.Json;
using Azure;
using Azure.Core;
using Azure.Core.Pipeline;
using Azure.Identity;
using Azure.Storage.Blobs;

const string Group = "/subscriptions/0000/resourceGroups/rg-shop", Account = Group + "/providers/Microsoft.Storage/storageAccounts/shopfiles";
const string Exports = Account + "/blobServices/default/containers/exports", Tests = Account + "/blobServices/default/containers/exports-test";
const string Write = "Microsoft.Storage/storageAccounts/blobServices/containers/blobs/write", Keys = "Microsoft.Storage/storageAccounts/listKeys/action";

// what the roles allow, shortened to what matters here. Actions are for the box, DataActions for what's in it
const string Blobs = "Microsoft.Storage/storageAccounts/blobServices/containers/blobs/";
Role owner = new("Owner", ["*"], [], []);
Role contributor = new("Contributor", ["*"], ["Microsoft.Authorization/*/Delete", "Microsoft.Authorization/*/Write"], []);
Role reader = new("Storage Blob Data Reader", ["Microsoft.Storage/storageAccounts/blobServices/containers/read"], [], [Blobs + "read"]);
Role data = new("Storage Blob Data Contributor", ["Microsoft.Storage/storageAccounts/blobServices/containers/read", "Microsoft.Storage/storageAccounts/blobServices/containers/write"], [], [Blobs + "read", Blobs + "write", Blobs + "delete", Blobs + "move/action", Blobs + "add/action"]);

// who there is: the app, its slot, and an identity that can be shared
Identity app = new("7f3a", "sites/shop-export"), slot = new("c410", "sites/shop-export/slots/staging"), shared = new("91d2", "userAssignedIdentities/id-shop", ClientId: "5b1c");

Assignment[] assignments = []; var runningAs = app; var refused = new HashSet<string>();          // changed by each case

// ---- stand-in 1: hands out tokens, the way App Service does. They run out so soon that none is kept
var b = WebApplication.CreateSlimBuilder(); b.Logging.ClearProviders();
var certificate = Certificate(); b.WebHost.ConfigureKestrel(k => { k.Listen(IPAddress.Loopback, 0); k.Listen(IPAddress.Loopback, 0, l => l.UseHttps(certificate)); });
b.WebHost.UseKestrelHttpsConfiguration();
var server = b.Build();
server.MapGet("/msi/token", (HttpRequest r) =>
{
    var who = r.Query["client_id"].ToString() is { Length: > 0 } id ? (id == shared.ClientId ? shared : throw new BadHttpRequestException("no such identity")) : runningAs;
    var until = DateTimeOffset.UtcNow.AddMinutes(4).ToUnixTimeSeconds();
    var token = $"{B64(new { alg = "HS256", typ = "JWT" })}.{B64(new { aud = r.Query["resource"].ToString(), oid = who.Oid, xms_mirid = $"{Group}/…/{who.Resource}", exp = until })}.c2lnbmF0dXJl";
    return Results.Json(new { access_token = token, expires_on = until.ToString(), resource = r.Query["resource"].ToString(), token_type = "Bearer", client_id = who.ClientId ?? who.Oid });
});

// ---- stand-in 2: a storage account. Who's calling, and does one of their roles allow this, here?
server.MapPut("/shopfiles/{container}/{blob}", async (string container, string blob, HttpContext c) =>
{
    var oid = Claims(c.Request.Headers.Authorization.ToString()["Bearer ".Length..]).GetProperty("oid").GetString()!;
    if (Allowed(oid, Write, $"{Account}/blobServices/default/containers/{container}", data: true) is not null)
    {
        c.Response.StatusCode = 201; c.Response.Headers.ETag = "\"1\""; c.Response.Headers.LastModified = DateTimeOffset.UtcNow.ToString("R"); return;
    }
    c.Response.StatusCode = 403; c.Response.ContentType = "application/xml"; c.Response.Headers["x-ms-error-code"] = "AuthorizationPermissionMismatch";
    await c.Response.WriteAsync("<?xml version=\"1.0\" encoding=\"utf-8\"?><Error><Code>AuthorizationPermissionMismatch</Code><Message>This request is not authorized to perform this operation using this permission.</Message></Error>");
});
await server.StartAsync();
var urls = server.Urls.ToArray(); var storage = new Uri(urls.First(u => u.StartsWith("https")) + "/shopfiles");
Environment.SetEnvironmentVariable("IDENTITY_ENDPOINT", urls.First(u => u.StartsWith("http:")) + "/msi/token"); Environment.SetEnvironmentVariable("IDENTITY_HEADER", "local");

// ---- the app: writes a file, with whatever identity it has
async Task<(string Oid, string Answer)> Export(string? clientId, string container = "exports")
{
    var credential = new ManagedIdentityCredential(clientId is null ? ManagedIdentityId.SystemAssigned : ManagedIdentityId.FromUserAssignedClientId(clientId));
    var oid = Claims((await credential.GetTokenAsync(new TokenRequestContext(["https://storage.azure.com/.default"]))).Token).GetProperty("oid").GetString()!;
    var options = new BlobClientOptions { Transport = new HttpClientTransport(new HttpClientHandler { ServerCertificateCustomValidationCallback = (_, cert, _, _) => cert?.Thumbprint == certificate.Thumbprint, UseProxy = false }) };
    options.Retry.MaxRetries = 0;
    var blob = new BlobServiceClient(storage, credential, options).GetBlobContainerClient(container).GetBlobClient("orders-2026-12-24.csv");
    try { return (oid, $"{(await blob.UploadAsync(BinaryData.FromString("id;total\n7;59.70"), overwrite: true)).GetRawResponse().Status}"); }
    catch (RequestFailedException e) { refused.Add(e.ErrorCode!); return (oid, $"{e.Status}"); }
}

async Task Case(string what, Identity asWho, string? clientId, string container, params Assignment[] roles)
{
    assignments = roles; runningAs = asWho; var (oid, answer) = await Export(clientId, container);
    foreach (var r in roles) Console.WriteLine($"{(r == roles[0] ? what : ""),-21}{r.Role.Name,-31}{r.Oid,-6}{r.Scope[(r.Scope.LastIndexOf('/') + 1)..],-14}{(r == roles[^1] ? $"{oid,-6}{container,-14}{answer}" : "")}");
}

Console.WriteLine($"{"",-21}{"role",-31}{"to",-6}{"on",-14}{"asks",-6}{"writes to",-14}answer");
await Case("the first help", app, null, "exports", new Assignment(app.Oid, contributor, Group));
await Case("even more", app, null, "exports", new Assignment(app.Oid, owner, Group));
await Case("to somebody else", app, null, "exports", new Assignment(shared.Oid, data, Account));
await Case("… who is named", app, shared.ClientId, "exports", new Assignment(shared.Oid, data, Account));
await Case("to the app itself", app, null, "exports", new Assignment(app.Oid, data, Exports));
await Case("the slot", slot, null, "exports", new Assignment(app.Oid, data, Exports));
await Case("… with its own role", slot, null, "exports-test", new(app.Oid, data, Exports), new(slot.Oid, data, Tests));
await Case("… somewhere else", slot, null, "exports", new(app.Oid, data, Exports), new(slot.Oid, data, Tests));
await Case("only for reading", app, null, "exports", new Assignment(app.Oid, reader, Exports));
assignments = [new(app.Oid, contributor, Group)];
Console.WriteLine($"\n403 is always: {string.Join(", ", refused)}\nmay Contributor fetch the account's key, which opens everything? {(Allowed(app.Oid, Keys, Account, data: false) is null ? "no" : "yes")}");
await server.StopAsync();

// one of the assignments has to fit in all three: the identity, the place (or one above it), and what the role allows
Assignment? Allowed(string oid, string action, string place, bool data) => assignments.FirstOrDefault(a =>
    a.Oid == oid && (place == a.Scope || place.StartsWith(a.Scope + "/"))
    && (data ? a.Role.DataActions : a.Role.Actions).Any(p => Fits(p, action)) && (data || !a.Role.NotActions.Any(p => Fits(p, action))));
static bool Fits(string pattern, string action) => System.Text.RegularExpressions.Regex.IsMatch(action, "^" + System.Text.RegularExpressions.Regex.Escape(pattern).Replace("\\*", ".*") + "$", System.Text.RegularExpressions.RegexOptions.IgnoreCase);

static string B64(object o) => Convert.ToBase64String(JsonSerializer.SerializeToUtf8Bytes(o)).TrimEnd('=').Replace('+', '-').Replace('/', '_');
static JsonElement Claims(string token) { var p = token.Split('.')[1].Replace('-', '+').Replace('_', '/'); return JsonDocument.Parse(Convert.FromBase64String(p.PadRight(p.Length + (4 - p.Length % 4) % 4, '='))).RootElement; }
static X509Certificate2 Certificate()
{
    using var key = RSA.Create(2048); var r = new CertificateRequest("CN=127.0.0.1", key, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
    return X509CertificateLoader.LoadPkcs12(r.CreateSelfSigned(DateTimeOffset.UtcNow.AddDays(-1), DateTimeOffset.UtcNow.AddDays(1)).Export(X509ContentType.Pfx), null);
}

record Role(string Name, string[] Actions, string[] NotActions, string[] DataActions);
record Identity(string Oid, string Resource, string? ClientId = null);
record Assignment(string Oid, Role Role, string Scope);
