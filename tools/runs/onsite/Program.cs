using System.Globalization;

// Your program in somebody else's house. Most jobs want a network, a server or a systemd of their own: ./lab.sh <job> makes them, with Docker and as root.
if (args is not ["whoami"]) { CultureInfo.CurrentCulture = CultureInfo.InvariantCulture; }
Dictionary<string, Func<Task>> jobs = new()
{
    ["out"] = Out.Run,                      // ten calls that fail in ten ways: after how long, and with which words?
    ["doctor"] = Doctor.Run,                // everything the program needs, asked before it's needed (lab.sh doctor)
    ["whoami"] = Portal.WhoAmI,             // the account, the folders and the variables that a program finds when it starts
    ["serve"] = Portal.Serve,               // the stand-in for what's installed: it needs a database at the start
    ["listen"] = Portal.Listen,             // the stand-in for that database: a port that somebody listens on
    ["settings"] = Settings.Run,            // a slip of the pen, thirty days, a list that's mixed, and a certificate that nobody knows (SQL=...)
    ["delivery"] = Delivery.Run,            // a list of fingerprints and a signature: what does the customer notice?
    ["waf"] = Waf.Run,                      // forty honest orders and a web application firewall (lab.sh waf)
    ["tenants"] = Tenants.Run,              // forty customers in one table: ten ways to read, and who sees whose orders (SQL=...)
    ["fleet"] = Fleet.Run,                  // forty databases on four versions, one update (SQL=...)
    ["neighbours"] = Neighbours.Run,        // one loud customer, 39 quiet ones, and one who wants yesterday back (after tenants and fleet)
};
foreach (var job in args) { Console.WriteLine($"\n== {job}"); await jobs[job](); }
