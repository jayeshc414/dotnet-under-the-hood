using System.Buffers.Binary;
using System.Collections.Concurrent;
using System.Net;
using System.Net.Sockets;
using System.Text;

namespace NetworkLab;

/// <summary>A name server for the zone "lab.", just large enough for the runs: A records with a lifetime, everything else doesn't exist.</summary>
static class NameServer
{
    public static readonly ConcurrentDictionary<string, (string Address, int Seconds)> Records = new(StringComparer.OrdinalIgnoreCase) { ["api.lab"] = ("10.77.0.2", 60), ["shop.lab"] = ("10.77.0.2", 5), ["stock.corp"] = ("10.77.0.2", 60) };
    public static readonly ConcurrentQueue<string> Asked = new();

    public static async Task RunAsync(IPAddress on)
    {
        using var socket = new UdpClient(new IPEndPoint(on, 53));
        while (true)
        {
            var q = await socket.ReceiveAsync();
            var (name, type, end) = Read(q.Buffer); Asked.Enqueue($"{name} {(type == 1 ? "A" : type == 28 ? "AAAA" : type)}");
            await socket.SendAsync(Answer(q.Buffer, name, type, end), q.RemoteEndPoint);
        }
    }

    static (string Name, int Type, int End) Read(byte[] q)
    {
        var name = new StringBuilder(); var i = 12;
        while (q[i] != 0) { if (name.Length > 0) { name.Append('.'); } name.Append(Encoding.ASCII.GetString(q, i + 1, q[i])); i += q[i] + 1; }
        return (name.ToString(), BinaryPrimitives.ReadUInt16BigEndian(q.AsSpan(i + 1)), i + 5);
    }

    static byte[] Answer(byte[] q, string name, int type, int end)
    {
        var known = Records.TryGetValue(name, out var r); var a = new List<byte>(q[..end]);
        a[2] = 0x85; a[3] = (byte)(known ? 0x80 : 0x83);                                          // an answer of the owner; 3 means "no such name"
        a[6] = 0; a[7] = (byte)(known && type == 1 ? 1 : 0); a[8] = a[9] = a[10] = a[11] = 0;
        if (known && type == 1) { a.AddRange([0xC0, 12, 0, 1, 0, 1, .. BitConverter.GetBytes(r.Seconds).Reverse(), 0, 4, .. IPAddress.Parse(r.Address).GetAddressBytes()]); }
        return [.. a];
    }
}
