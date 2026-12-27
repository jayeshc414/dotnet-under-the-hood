using System.Text;

/// <summary>The same word, two ways to write it down, and two ways to read it.</summary>
static class Letters
{
    static string Hex(byte[] b) => string.Join(' ', b.Select(x => x.ToString("X2")));
    public static void Run()
    {
        var old = Encoding.GetEncoding(1252); const string word = "Kühler";
        Console.WriteLine($"{word} in Windows-1252: {Hex(old.GetBytes(word))}\n{word} in UTF-8:        {Hex(Encoding.UTF8.GetBytes(word))}");
        Console.WriteLine($"1252 read as UTF-8:  {Encoding.UTF8.GetString(old.GetBytes(word))}   the letter is gone: {Hex(Encoding.UTF8.GetBytes(Encoding.UTF8.GetString(old.GetBytes(word))))}");
        Console.WriteLine($"UTF-8 read as 1252:  {old.GetString(Encoding.UTF8.GetBytes(word))}   can be turned back: {Encoding.UTF8.GetString(old.GetBytes(old.GetString(Encoding.UTF8.GetBytes(word))))}");
        var file = old.GetBytes(Articles.Csv()); var read = Encoding.UTF8.GetString(file);
        Console.WriteLine($"the whole file: {read.Split('\n').Count(l => l.Contains('\uFFFD')):N0} of {Articles.All.Count:N0} articles have a broken name; exceptions: none");
        var strict = new UTF8Encoding(false, throwOnInvalidBytes: true);
        foreach (var (name, bytes) in new[] { ("their file, in 1252", file), ("the same in UTF-8", Encoding.UTF8.GetBytes(Articles.Csv())) })
        {
            try { strict.GetString(bytes); Console.WriteLine($"strict UTF-8 on {name}: all right"); } catch (DecoderFallbackException e) { Console.WriteLine($"strict UTF-8 on {name}: {e.GetType().Name} at byte {e.Index}"); }
        }
    }
}
