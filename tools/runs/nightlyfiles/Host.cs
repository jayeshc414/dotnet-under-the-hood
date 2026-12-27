using System.Diagnostics;
using Renci.SshNet;

/// <summary>A real SFTP server on this machine. Overnight, another one with another key takes its place. Who notices?</summary>
static class Host
{
    public static async Task Run(string dir)
    {
        static async Task<string> Sh(string file, params string[] args) { using var p = Process.Start(new ProcessStartInfo(file, args) { RedirectStandardOutput = true, RedirectStandardError = true })!; var o = await p.StandardOutput.ReadToEndAsync() + await p.StandardError.ReadToEndAsync(); await p.WaitForExitAsync(); return o; }
        foreach (var k in new[] { "real", "stranger", "me" }) { await Sh("ssh-keygen", "-q", "-t", "ed25519", "-N", "", "-f", Path.Combine(dir, k)); }
        var auth = Path.Combine(dir, "authorized"); File.Copy(Path.Combine(dir, "me.pub"), auth); var data = Directory.CreateDirectory(Path.Combine(dir, "out")).FullName; File.WriteAllText(Path.Combine(data, "prices.csv"), Articles.Csv());
        Process Server(string key)
        {
            var conf = Path.Combine(dir, "sshd.conf"); File.WriteAllText(conf, $"Port 2222\nListenAddress 127.0.0.1\nHostKey {Path.Combine(dir, key)}\nAuthorizedKeysFile {auth}\nStrictModes no\nPasswordAuthentication no\nUsePAM no\nSubsystem sftp internal-sftp\nPidFile none\n");
            return Process.Start(new ProcessStartInfo("/usr/sbin/sshd", ["-D", "-f", conf]) { RedirectStandardError = true })!;
        }
        string Fetch(string? expected)
        {
            using var key = new PrivateKeyFile(Path.Combine(dir, "me")); using var sftp = new SftpClient(new ConnectionInfo("127.0.0.1", 2222, Environment.UserName, new PrivateKeyAuthenticationMethod(Environment.UserName, key))); string? seen = null;
            sftp.HostKeyReceived += (_, e) => { seen = e.FingerPrintSHA256; if (expected is not null) { e.CanTrust = e.FingerPrintSHA256 == expected; } };
            try { sftp.Connect(); using var m = new MemoryStream(); sftp.DownloadFile(data + "/prices.csv", m); last = seen!; return $"{m.Length:N0} bytes from the server with the key {seen![..10]}…"; } catch (Exception e) { return $"{e.GetType().Name}: {e.Message} (key {seen?[..10]}…)"; }
        }
        Directory.CreateDirectory("/run/sshd");
        using (var s = Server("real")) { await Task.Delay(800); Console.WriteLine($"monday, no check:    {Fetch(null)}"); s.Kill(true); await s.WaitForExitAsync(); }
        var known = last;
        using (var s = Server("stranger")) { await Task.Delay(800); Console.WriteLine($"tuesday, no check:   {Fetch(null)}"); Console.WriteLine($"tuesday, with check: {Fetch(known)}"); s.Kill(true); await s.WaitForExitAsync(); }
    }
    static string last = "";
}
