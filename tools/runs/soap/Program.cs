using System.Diagnostics;
using System.Globalization;
using System.Net;
using System.Text;
using System.Text.Json;
using CoreWCF.Configuration;
using CoreWCF.Description;
using Microsoft.AspNetCore.Http.Features;

// Talking to a system from 2009: SOAP over HTTP, with a real server (CoreWCF) and a real client (System.ServiceModel).
// dotnet run -c Release -- wire | order | fault | big | clients | dispose | dates | by-hand | schema | security | serve
CultureInfo.DefaultThreadCurrentCulture = CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
var what = args.Length == 0 ? ["wire", "order", "fault", "big", "clients", "dispose", "dates", "by-hand", "schema", "security"] : args;

var wire = new List<(string Way, string Body)>(); var connections = new System.Collections.Concurrent.ConcurrentDictionary<string, int>();
var b = WebApplication.CreateBuilder(); b.Logging.ClearProviders(); b.WebHost.UseUrls(Environment.GetEnvironmentVariable("SOAP_URL") ?? "http://127.0.0.1:0");
b.Services.AddServiceModelServices().AddServiceModelMetadata();
var app = b.Build();
app.Use(async (http, next) =>
{
    connections.AddOrUpdate(http.Connection.Id, 1, (_, n) => n + 1);
    if (http.Request.Method != "POST") { await next(); return; }
    http.Request.EnableBuffering();
    var ask = await new StreamReader(http.Request.Body, leaveOpen: true).ReadToEndAsync(); http.Request.Body.Position = 0;
    var real = http.Features.Get<IHttpResponseBodyFeature>()!; using var copy = new MemoryStream(); var mine = new StreamResponseBodyFeature(copy);
    http.Features.Set<IHttpResponseBodyFeature>(mine);
    await next();
    await mine.CompleteAsync(); http.Features.Set(real);
    var bytes = copy.ToArray(); var answer = Encoding.UTF8.GetString(bytes); await http.Response.Body.WriteAsync(bytes);
    lock (wire) { wire.Add(($"POST {http.Request.Path}  SOAPAction: {http.Request.Headers["SOAPAction"]}  {http.Request.ContentType}", ask)); wire.Add(($"{http.Response.StatusCode} {(HttpStatusCode)http.Response.StatusCode}  {http.Response.ContentType}", answer)); }
});
((IApplicationBuilder)app).UseServiceModel(s =>
{
    s.AddService<OldSystem>();
    s.AddServiceEndpoint<OldSystem, IOrderService>(new CoreWCF.BasicHttpBinding(), "/OrderService.svc");
    app.Services.GetRequiredService<ServiceMetadataBehavior>().HttpGetEnabled = true;
});
await app.StartAsync();
var address = app.Urls.First() + "/OrderService.svc";

static Order Sample(int customer = 10042) => new()
{
    CustomerNo = customer, DeliveryDate = new DateTime(2026, 5, 4), Reference = "tractor 7",
    Lines = [new() { ArticleNo = "AB-1000", Quantity = 3, Price = 12.40m }, new() { ArticleNo = "AB-2000", Quantity = 1, Price = 240.00m }],
};
System.ServiceModel.ChannelFactory<IOrderClient> Factory(Action<System.ServiceModel.BasicHttpBinding>? change = null)
{
    var binding = new System.ServiceModel.BasicHttpBinding(); change?.Invoke(binding);
    return new(binding, new System.ServiceModel.EndpointAddress(address));
}
static string Pretty(string xml) { try { return System.Xml.Linq.XDocument.Parse(xml).ToString(); } catch { return xml; } }

foreach (var job in what)
{
    Console.WriteLine($"\n== {job}"); wire.Clear();
    switch (job)
    {
        case "wire":
        {
            using var f = Factory(); var client = f.CreateChannel();
            var receipt = await client.PlaceOrderAsync(Sample());
            foreach (var (way, body) in wire) { Console.WriteLine($"{way}\n{Pretty(body)}\n"); }
            var json = JsonSerializer.Serialize(Sample(), JsonSerializerOptions.Web);
            Console.WriteLine($"order {receipt.OrderNo}, {receipt.Pieces} pieces, {receipt.Total}");
            Console.WriteLine($"the question: {Encoding.UTF8.GetByteCount(wire[0].Body)} bytes as SOAP, {Encoding.UTF8.GetByteCount(json)} as JSON");
            Console.WriteLine(json);
            break;
        }
        case "order":
        {
            // Written by hand, or by a program that doesn't know the rule: the elements come in another order.
            using var http = new HttpClient();
            async Task<string> Send(string name, string line, string ns = Ns.Orders)
            {
                OldSystem.Seen = null;
                var body = $"""<s:Envelope xmlns:s="http://schemas.xmlsoap.org/soap/envelope/"><s:Body><PlaceOrder xmlns="{Ns.Orders}"><order xmlns:o="{ns}"><o:CustomerNo>10042</o:CustomerNo><o:DeliveryDate>2026-05-04T00:00:00</o:DeliveryDate><o:Lines><o:OrderLine>{line}</o:OrderLine></o:Lines></order></PlaceOrder></s:Body></s:Envelope>""";
                using var q = new HttpRequestMessage(HttpMethod.Post, address) { Content = new StringContent(body, Encoding.UTF8, "text/xml") }; q.Headers.Add("SOAPAction", $"\"{Ns.Orders}/OrderService/PlaceOrder\"");
                using var a = await http.SendAsync(q); var l = OldSystem.Seen?.Lines?.FirstOrDefault();
                var result = $"{(int)a.StatusCode}, the server read: article {l?.ArticleNo ?? "null"}, price {l?.Price.ToString() ?? "null"}, quantity {l?.Quantity.ToString() ?? "null"}, customer {OldSystem.Seen?.CustomerNo.ToString() ?? "null"}; answer: {System.Text.RegularExpressions.Regex.Match(await a.Content.ReadAsStringAsync(), "<Total>.*?</Total>|<faultstring.*?</faultstring>").Value}";
                Console.WriteLine($"{name,-34} {result}"); return result;
            }
            await Send("as in the contract", "<o:ArticleNo>AB-1000</o:ArticleNo><o:Price>12.40</o:Price><o:Quantity>3</o:Quantity>");
            await Send("quantity before price", "<o:ArticleNo>AB-1000</o:ArticleNo><o:Quantity>3</o:Quantity><o:Price>12.40</o:Price>");
            await Send("quantity first", "<o:Quantity>3</o:Quantity><o:ArticleNo>AB-1000</o:ArticleNo><o:Price>12.40</o:Price>");
            await Send("a typo: Quantitiy", "<o:ArticleNo>AB-1000</o:ArticleNo><o:Price>12.40</o:Price><o:Quantitiy>3</o:Quantitiy>");
            await Send("another namespace", "<o:ArticleNo>AB-1000</o:ArticleNo><o:Price>12.40</o:Price><o:Quantity>3</o:Quantity>", "http://erp.example/orders/2010");
            break;
        }
        case "fault":
        {
            using var f = Factory(); var client = f.CreateChannel();
            foreach (var customer in new[] { 99999, 0 })
            {
                try { await client.PlaceOrderAsync(Sample(customer)); }
                catch (System.ServiceModel.FaultException<OrderFault> e) { Console.WriteLine($"customer {customer}: FaultException<OrderFault> code {e.Detail.Code}, \"{e.Detail.Text}\", reason \"{e.Message}\""); }
                catch (System.ServiceModel.FaultException e) { Console.WriteLine($"customer {customer}: FaultException \"{e.Message}\""); }
                Console.WriteLine($"  on the wire: {wire[^1].Way}\n{Pretty(wire[^1].Body)}");
            }
            break;
        }
        case "big":
        {
            using var f = Factory(); var client = f.CreateChannel(); int ok = 0;
            var d = new System.ServiceModel.BasicHttpBinding(); Console.WriteLine($"defaults: MaxReceivedMessageSize {d.MaxReceivedMessageSize:N0}, SendTimeout {d.SendTimeout}, OpenTimeout {d.OpenTimeout}, MaxArrayLength {d.ReaderQuotas.MaxArrayLength:N0}");
            // The largest list that still gets through, by halving.
            int low = 1, high = 5000;
            while (low < high) { var mid = (low + high + 1) / 2; try { ok = (await client.GetArticlesAsync(1, mid)).Count; low = mid; } catch (System.ServiceModel.CommunicationException) { high = mid - 1; } }
            await client.GetArticlesAsync(1, low); var size = Encoding.UTF8.GetByteCount(wire[^1].Body);
            Console.WriteLine($"{low} articles get through ({size:N0} bytes, {size / low} each)");
            try { await client.GetArticlesAsync(1, low + 1); } catch (Exception e) { Console.WriteLine($"{low + 1}: {e.GetType().Name}: {e.Message}"); }
            using var f2 = Factory(x => x.MaxReceivedMessageSize = 50_000_000); var all = await f2.CreateChannel().GetArticlesAsync(1, 48_000);
            Console.WriteLine($"with a limit of 50 MB: {all.Count:N0} articles, {Encoding.UTF8.GetByteCount(wire[^1].Body):N0} bytes in one answer");
            break;
        }
        case "clients":
        {
            const int n = 300; var order = Sample();
            using (var warm = Factory()) { await warm.CreateChannel().PlaceOrderAsync(order); }
            connections.Clear(); var clock = Stopwatch.StartNew();
            using (var one = Factory()) { var client = one.CreateChannel(); for (var i = 0; i < n; i++) { await client.PlaceOrderAsync(order); } }
            Console.WriteLine($"one factory, one channel:              {clock.Elapsed.TotalMilliseconds / n:0.00} ms per call, {connections.Count} connections"); connections.Clear();
            clock.Restart();
            using (var one = Factory()) { for (var i = 0; i < n; i++) { var client = one.CreateChannel(); await client.PlaceOrderAsync(order); ((System.ServiceModel.IClientChannel)client).Close(); } }
            Console.WriteLine($"one factory, a new channel each time:  {clock.Elapsed.TotalMilliseconds / n:0.00} ms per call, {connections.Count} connections"); connections.Clear();
            clock.Restart();
            for (var i = 0; i < n; i++) { using var each = Factory(); await each.CreateChannel().PlaceOrderAsync(order); }
            Console.WriteLine($"a new factory each time:               {clock.Elapsed.TotalMilliseconds / n:0.00} ms per call, {connections.Count} connections"); connections.Clear();
            break;
        }
        case "dispose":
        {
            // Opening fails with one error. What does your code get to see?
            System.ServiceModel.ChannelFactory<IOrderClient> Broken() => new(new System.ServiceModel.WSHttpBinding(System.ServiceModel.SecurityMode.Message), new System.ServiceModel.EndpointAddress("https://127.0.0.1:1/OrderService.svc"));
            async Task Try(string name, Func<Task> run) { try { await run(); } catch (Exception e) { Console.WriteLine($"{name,-12} {e.GetType().Name}: {e.Message.Split('\n')[0]}"); } }
            await Try("using", () => { using var f = Broken(); f.Open(); return Task.CompletedTask; });
            await Try("await using", async () => { await using var f = Broken(); f.Open(); await Task.Yield(); });
            await Try("Abort", () => { var f = Broken(); try { f.Open(); f.Close(); return Task.CompletedTask; } catch { f.Abort(); throw; } });
            break;
        }
        case "dates":
        {
            using var f = Factory(); var client = f.CreateChannel();
            Console.WriteLine($"this computer: {TimeZoneInfo.Local.Id}");
            foreach (var kind in new[] { DateTimeKind.Unspecified, DateTimeKind.Local, DateTimeKind.Utc })
            {
                var back = await client.EchoAsync(new DateTime(2026, 5, 4, 0, 0, 0, kind));
                var text = System.Text.RegularExpressions.Regex.Match(wire[^2].Body, "<when>(.*?)</when>").Groups[1].Value;
                Console.WriteLine($"  {kind,-12} on the wire {text,-28} back here {back:yyyy-MM-dd HH:mm} {back.Kind}");
            }
            var s = new System.Runtime.Serialization.DataContractSerializer(typeof(DateTime));
            foreach (var zone in new[] { "Europe/Berlin", "Asia/Kolkata", "UTC", "America/New_York" })
            {
                // What a server in this zone does with 4 May, midnight in Germany.
                var there = TimeZoneInfo.ConvertTime(new DateTimeOffset(2026, 5, 4, 0, 0, 0, TimeSpan.FromHours(2)), TimeZoneInfo.FindSystemTimeZoneById(zone));
                Console.WriteLine($"  2026-05-04T00:00:00+02:00, read in {zone,-17} {there:yyyy-MM-dd HH:mm}");
            }
            break;
        }
        case "by-hand":
        {
            // One call, without any package: XML out, XML in.
            using var http = new HttpClient(); System.Xml.Linq.XNamespace s = "http://schemas.xmlsoap.org/soap/envelope/", o = Ns.Orders;
            var letter = new System.Xml.Linq.XElement(s + "Envelope", new System.Xml.Linq.XElement(s + "Body", new System.Xml.Linq.XElement(o + "GetArticles", new System.Xml.Linq.XElement(o + "from", 1), new System.Xml.Linq.XElement(o + "count", 2))));
            using var q = new HttpRequestMessage(HttpMethod.Post, address) { Content = new StringContent(letter.ToString(), Encoding.UTF8, "text/xml") };
            q.Headers.Add("SOAPAction", $"\"{Ns.Orders}/OrderService/GetArticles\"");
            using var a = await http.SendAsync(q); var xml = System.Xml.Linq.XDocument.Parse(await a.Content.ReadAsStringAsync());
            foreach (var x in xml.Descendants(o + "Article")) { Console.WriteLine($"{x.Element(o + "No")?.Value}  {x.Element(o + "Name")?.Value}  {(decimal?)x.Element(o + "Price")}"); }
            break;
        }
        case "schema":
        {
            // The contract as a referee: the description of the service contains a schema, and .NET can check a message against it.
            using var http = new HttpClient(); System.Xml.Linq.XNamespace xs = "http://www.w3.org/2001/XMLSchema", o = Ns.Orders;
            var wsdl = System.Xml.Linq.XDocument.Parse(await http.GetStringAsync(address + "?singleWsdl")); var set = new System.Xml.Schema.XmlSchemaSet();
            foreach (var schema in wsdl.Descendants(xs + "schema")) { using var r = schema.CreateReader(); set.Add(null, r); }
            set.Compile();
            foreach (var (name, line) in new[]
            {
                ("as in the contract", "<ArticleNo>AB-1000</ArticleNo><Price>12.40</Price><Quantity>3</Quantity>"),
                ("quantity before price", "<ArticleNo>AB-1000</ArticleNo><Quantity>3</Quantity><Price>12.40</Price>"),
                ("a typo: Quantitiy", "<ArticleNo>AB-1000</ArticleNo><Price>12.40</Price><Quantitiy>3</Quantitiy>"),
                ("a comma in the price", "<ArticleNo>AB-1000</ArticleNo><Price>12,40</Price><Quantity>3</Quantity>"),
                ("no price at all", "<ArticleNo>AB-1000</ArticleNo><Quantity>3</Quantity>"),
            })
            {
                var body = System.Xml.Linq.XDocument.Parse($"""<PlaceOrder xmlns="{Ns.Orders}"><order><CustomerNo>10042</CustomerNo><DeliveryDate>2026-05-04T00:00:00</DeliveryDate><Lines><OrderLine>{line}</OrderLine></Lines></order></PlaceOrder>""");
                var said = "all right"; System.Xml.Schema.Extensions.Validate(body, set, (_, e) => said = said == "all right" ? e.Message.Replace($" in namespace '{Ns.Orders}'", "") : said);
                Console.WriteLine($"{name,-24} {said}");
            }
            break;
        }
        case "security":
        {
            // Which kinds of signing in does the client of today still know?
            foreach (var (name, make) in new (string, Func<System.ServiceModel.Channels.Binding>)[]
            {
                ("transport (https), user and password", () => { var x = new System.ServiceModel.BasicHttpBinding(System.ServiceModel.BasicHttpSecurityMode.Transport); x.Security.Transport.ClientCredentialType = System.ServiceModel.HttpClientCredentialType.Basic; return x; }),
                ("transport (https), certificate", () => { var x = new System.ServiceModel.BasicHttpBinding(System.ServiceModel.BasicHttpSecurityMode.Transport); x.Security.Transport.ClientCredentialType = System.ServiceModel.HttpClientCredentialType.Certificate; return x; }),
                ("https, and the user in the letter", () => { var x = new System.ServiceModel.WSHttpBinding(System.ServiceModel.SecurityMode.TransportWithMessageCredential); x.Security.Message.ClientCredentialType = System.ServiceModel.MessageCredentialType.UserName; return x; }),
                ("the letter itself encrypted", () => new System.ServiceModel.WSHttpBinding(System.ServiceModel.SecurityMode.Message)),
            })
            {
                try
                {
                    var f = new System.ServiceModel.ChannelFactory<IOrderClient>(make(), new System.ServiceModel.EndpointAddress("https://127.0.0.1:1/OrderService.svc"));   // no using: it would hide the reason
                    f.Credentials.UserName.UserName = "portal"; f.Credentials.UserName.Password = "x"; f.Open(); Console.WriteLine($"{name,-40} works");
                }
                catch (Exception e) { Console.WriteLine($"{name,-40} {e.GetType().Name}: {e.Message.Split('\n')[0]}"); }
            }
            break;
        }
        case "serve": Console.WriteLine($"{address}?wsdl"); await Task.Delay(TimeSpan.FromMinutes(3)); break;
        default: Console.WriteLine($"don't know '{job}'"); break;
    }
}
await app.StopAsync();
