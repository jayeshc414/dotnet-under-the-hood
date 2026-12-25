using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using System.Text;

/// <summary>The published server (REDIS_CLONE_SERVER is the path of redis-clone.dll) in a process of its own.</summary>
sealed class Server : IAsyncDisposable
{
    static readonly string Dll = Environment.GetEnvironmentVariable("REDIS_CLONE_SERVER") ?? throw new InvalidOperationException("Set REDIS_CLONE_SERVER to the path of redis-clone.dll");
    readonly Process _process;
    readonly StringBuilder _output = new();

    public int Port { get; }
    public string Dir { get; }
    public int Pid => _process.Id;
    public string Output { get { lock (_output) { return _output.ToString(); } } }

    Server(string dir, string[] options)
    {
        (Port, Dir) = (FreePort(), dir);
        var info = new ProcessStartInfo("dotnet") { RedirectStandardOutput = true, RedirectStandardError = true };
        foreach (var a in (string[])[Dll, "--port", $"{Port}", "--bind", "127.0.0.1", "--dir", dir, .. options]) { info.ArgumentList.Add(a); }
        _process = new Process { StartInfo = info };
        void Keep(object _, DataReceivedEventArgs e) { lock (_output) { _output.AppendLine(e.Data); } }
        _process.OutputDataReceived += Keep;
        _process.ErrorDataReceived += Keep;
        _process.Start();
        _process.BeginOutputReadLine();
        _process.BeginErrorReadLine();
    }

    /// <summary>A port of the system's choice, so that several jobs can run side by side.</summary>
    static int FreePort()
    {
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        return ((IPEndPoint)listener.LocalEndpoint).Port;
    }

    public static string NewDir() => Directory.CreateTempSubdirectory("redisclone").FullName;

    public static Task<Server> Start(params string[] options) => StartIn(NewDir(), options);

    public static async Task<Server> StartIn(string dir, params string[] options)
    {
        var server = new Server(dir, options);
        for (var i = 0; i < 300; i++)
        {
            if (server._process.HasExited) { break; }
            try { using var c = await server.Connect(); await c.Send("PING"); return server; }
            catch (SocketException) { await Task.Delay(50); }
        }
        await Task.Delay(200);
        throw new InvalidOperationException("the server did not start: " + server.Output);
    }

    public Task<Client> Connect() => Client.Connect(Port);

    /// <summary>kill -9: no goodbye, no flush.</summary>
    public void Kill() { _process.Kill(); _process.WaitForExit(); }

    public string Status(string field) => File.ReadLines($"/proc/{Pid}/status").First(l => l.StartsWith(field + ":", StringComparison.Ordinal)).Split(':')[1].Trim();

    public ValueTask DisposeAsync()
    {
        if (!_process.HasExited) { Kill(); }
        _process.Dispose();
        return ValueTask.CompletedTask;
    }
}

/// <summary>A small RESP client that shows replies as text.</summary>
sealed class Client : IDisposable
{
    readonly Socket _socket = new(AddressFamily.InterNetwork, SocketType.Stream, ProtocolType.Tcp) { NoDelay = true };
    readonly byte[] _buffer = new byte[64 * 1024];
    int _from, _to;

    public static async Task<Client> Connect(int port)
    {
        var c = new Client();
        await c._socket.ConnectAsync(IPAddress.Loopback, port);
        return c;
    }

    static byte[] Bytes(string[] args) => Encoding.UTF8.GetBytes($"*{args.Length}\r\n" + string.Concat(args.Select(a => $"${Encoding.UTF8.GetByteCount(a)}\r\n{a}\r\n")));

    public async Task<string> Send(params string[] args) { await Post(args); return await Receive(); }
    public async Task Post(params string[] args) => await _socket.SendAsync(Bytes(args));
    public async Task Raw(byte[] bytes, int replies) { await _socket.SendAsync(bytes); for (var i = 0; i < replies; i++) { await Receive(); } }

    /// <summary>Resets the connection, as a process that dies does.</summary>
    public void Crash() { _socket.LingerState = new LingerOption(true, 0); _socket.Close(); }

    async ValueTask<byte> Next()
    {
        if (_from == _to)
        {
            _to = await _socket.ReceiveAsync(_buffer);
            _from = 0;
            if (_to == 0) { throw new EndOfStreamException(); }
        }
        return _buffer[_from++];
    }

    async Task<string> Line()
    {
        var sb = new StringBuilder();
        for (var b = await Next(); b != '\r'; b = await Next()) { sb.Append((char)b); }
        await Next();
        return sb.ToString();
    }

    public async Task<string> Receive()
    {
        var line = await Line();
        var rest = line[1..];
        switch (line[0])
        {
            case '$':
                if (rest == "-1") { return "(nil)"; }
                var bytes = new byte[int.Parse(rest)];
                for (var i = 0; i < bytes.Length; i++) { bytes[i] = await Next(); }
                await Line();
                return Encoding.UTF8.GetString(bytes);
            case '*':
                if (rest == "-1") { return "(nil)"; }
                var items = new List<string>();
                for (var i = 0; i < int.Parse(rest); i++) { items.Add(await Receive()); }
                return $"[{string.Join(", ", items)}]";
            default:
                return line[0] == '-' ? "ERROR " + rest : rest;
        }
    }

    public async Task<string> Info(string field) =>
        (await Send("INFO")).Split("\r\n").First(l => l.StartsWith(field + ":", StringComparison.Ordinal)).Split(':')[1];

    public void Dispose() => _socket.Dispose();
}
