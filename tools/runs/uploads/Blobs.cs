using System.Diagnostics;
using System.Text;
using Azure;
using Azure.Storage.Blobs;
using Azure.Storage.Blobs.Models;
using Azure.Storage.Blobs.Specialized;
using Azure.Storage.Sas;

namespace Uploads;

/// <summary>The API only signs an address. The file goes straight to the storage, in blocks.</summary>
public static class Blobs
{
    static readonly BlobServiceClient Service = new("UseDevelopmentStorage=true", new BlobClientOptions { Retry = { MaxRetries = 0 } });

    static Uri Sign(BlobClient blob, BlobSasPermissions may, TimeSpan time) => blob.GenerateSasUri(new BlobSasBuilder(may, DateTimeOffset.UtcNow + time) { BlobContainerName = blob.BlobContainerName, BlobName = blob.Name, Resource = "b", StartsOn = DateTimeOffset.UtcNow.AddMinutes(-5) });

    static async Task<string> TryAsync(Func<Task> what) { try { await what(); return "works"; } catch (RequestFailedException e) { return $"{e.Status} {e.ErrorCode}"; } }

    public static async Task RunAsync()
    {
        var box = Service.GetBlobContainerClient("incoming"); await box.CreateIfNotExistsAsync(); var blob = box.GetBlobClient($"{Guid.CreateVersion7()}");
        var t = Stopwatch.GetTimestamp(); Uri address = null!; for (var i = 0; i < 1000; i++) address = Sign(blob, BlobSasPermissions.Create | BlobSasPermissions.Write, TimeSpan.FromMinutes(10));
        Console.WriteLine($"  1,000 addresses signed in {Stopwatch.GetElapsedTime(t).TotalMilliseconds:0} ms, without asking the storage"); Console.WriteLine("  " + address.Query.Replace("&", " & ")[..Math.Min(260, address.Query.Length)]);

        var direct = new BlockBlobClient(address); var file = Ways.MakeFile(200);
        foreach (var (mb, parallel) in new[] { (4, 1), (4, 8) })
        {
            var s = Stopwatch.StartNew(); var ids = new List<string>(); var gate = new SemaphoreSlim(parallel); var all = new List<Task>();
            for (var i = 0; i * mb < 200; i++)
            {
                var (nr, id) = (i, Convert.ToBase64String(Encoding.ASCII.GetBytes($"{i:D6}"))); ids.Add(id); await gate.WaitAsync();
                all.Add(Task.Run(async () => { try { await using var f = File.OpenRead(file); f.Position = nr * mb * 1_000_000L; var part = new byte[mb * 1_000_000]; await f.ReadExactlyAsync(part); await direct.StageBlockAsync(id, new MemoryStream(part)); } finally { gate.Release(); } }));
            }
            await Task.WhenAll(all); var before = await TryAsync(async () => await blob.GetPropertiesAsync()); await direct.CommitBlockListAsync(ids);
            Console.WriteLine($"  200 MB in {ids.Count} blocks of {mb} MB, {parallel} at a time: {s.ElapsedMilliseconds:N0} ms; before the list of blocks is sent, the file is \"{before}\"; after it {(await blob.GetPropertiesAsync()).Value.ContentLength:N0} bytes");
        }

        Console.WriteLine($"  the same address, reading: {await TryAsync(() => new BlobClient(address).DownloadContentAsync())}");
        Console.WriteLine($"  the same signature, somebody else's file: {await TryAsync(() => new BlobClient(new Uri(address.ToString().Replace(blob.Name, "invoice-7"))).UploadAsync(BinaryData.FromString("x")))}");
        var old = Sign(blob, BlobSasPermissions.Write, TimeSpan.FromSeconds(1)); await Task.Delay(2500);
        Console.WriteLine($"  after its time is up: {await TryAsync(() => new BlobClient(old).UploadAsync(BinaryData.FromString("x"), overwrite: true))}");
        var wrong = box.GetBlobClient($"{Guid.CreateVersion7()}"); var to = new BlobClient(Sign(wrong, BlobSasPermissions.Create | BlobSasPermissions.Write, TimeSpan.FromMinutes(10)));
        Console.WriteLine($"  a program instead of a picture, and 60 MB instead of 2: {await TryAsync(() => to.UploadAsync(new MemoryStream([.. "MZ"u8.ToArray(), .. new byte[60_000_000]])))}");
        var start = (await wrong.DownloadContentAsync(new BlobDownloadOptions { Range = new HttpRange(0, 16) })).Value.Content.ToArray();
        Console.WriteLine($"  what the check afterwards sees: {(await wrong.GetPropertiesAsync()).Value.ContentLength:N0} bytes, starts like {Names.LooksLike(start)}, read {start.Length} bytes for it");
        await box.DeleteAsync();
    }

    /// <summary>Somebody goes into a tunnel when 90 % are through.</summary>
    public static async Task BrokenAsync()
    {
        var file = Ways.MakeFile(200); await using var s = await Running.StartAsync("open"); long sent = 0;
        try { await s.Client.PutAsync("/files", new Tunnel(file, 0.9, n => sent += n)); } catch (Exception e) { Console.WriteLine($"  in one piece: {e.GetType().Name} after {sent / 1e6:0} MB"); }
        await s.Client.PutAsync("/files", new Tunnel(file, 1.1, n => sent += n)); Console.WriteLine($"  in one piece: {sent / 1e6:0} MB sent until it's there");

        var box = Service.GetBlobContainerClient("incoming2"); await box.CreateIfNotExistsAsync(); var blob = box.GetBlockBlobClient("film"); sent = 0;
        async Task PartAsync(int i) { var part = new byte[4_000_000]; await using var f = File.OpenRead(file); f.Position = i * 4_000_000L; await f.ReadExactlyAsync(part); if (i == 45 && sent <= 180_000_000) { sent += 2_000_000; throw new IOException("tunnel"); } await blob.StageBlockAsync(Convert.ToBase64String(Encoding.ASCII.GetBytes($"{i:D6}")), new MemoryStream(part)); sent += part.Length; }
        try { for (var i = 0; i < 50; i++) await PartAsync(i); } catch (IOException) { Console.WriteLine($"  in blocks: broken off after {sent / 1e6:0} MB"); }
        var there = (await blob.GetBlockListAsync(BlockListTypes.Uncommitted)).Value.UncommittedBlocks.Select(x => x.Name).ToHashSet(); Console.WriteLine($"  the storage knows {there.Count} blocks");
        for (var i = 0; i < 50; i++) if (!there.Contains(Convert.ToBase64String(Encoding.ASCII.GetBytes($"{i:D6}")))) await PartAsync(i);
        await blob.CommitBlockListAsync(Enumerable.Range(0, 50).Select(i => Convert.ToBase64String(Encoding.ASCII.GetBytes($"{i:D6}")))); Console.WriteLine($"  in blocks: {sent / 1e6:0} MB sent until it's there, {(await blob.GetPropertiesAsync()).Value.ContentLength:N0} bytes"); await box.DeleteAsync();
    }

    sealed class Tunnel(string file, double breaksAt, Action<int> sent) : HttpContent
    {
        protected override async Task SerializeToStreamAsync(Stream stream, System.Net.TransportContext? context)
        {
            await using var f = File.OpenRead(file); var part = new byte[1_000_000]; long n = 0; int read;
            while ((read = await f.ReadAsync(part)) > 0) { if (n >= f.Length * breaksAt) throw new IOException("tunnel"); await stream.WriteAsync(part.AsMemory(0, read)); n += read; sent(read); }
        }
        protected override bool TryComputeLength(out long length) { length = new FileInfo(file).Length; return true; }
    }
}
