using System.Globalization;
using System.Text;

// What can go wrong with a file that lies in a folder every night. Everything here is made up, except for what .NET does with it.
// dotnet run -c Release -- half | letters | split | fixed | import | guards | column | host
CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
var dir = Directory.CreateTempSubdirectory("nightly-").FullName;
try
{
    foreach (var job in args.Length == 0 ? ["half", "letters", "split", "fixed", "import", "guards", "column"] : args)
    {
        Console.WriteLine($"\n== {job}");
        switch (job)
        {
            case "half": await Half.Run(dir); break;
            case "letters": Letters.Run(); break;
            case "split": Splitting.Run(); break;
            case "fixed": Fixed.Run(); break;
            case "import": Import.Run(dir); break;
            case "guards": Guards.Run(); break;
            case "column": NewColumn.Run(); break;
            case "host": await Host.Run(dir); break;     // wants an SSH server on this machine: /usr/sbin/sshd
            default: Console.WriteLine($"don't know '{job}'"); break;
        }
    }
}
finally { Directory.Delete(dir, true); }
