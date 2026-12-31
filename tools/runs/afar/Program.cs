using System.Globalization;

// Looking for a fault on a machine that you can't get at. ./lab.sh <job> prepares what a job needs (a second version, a slow network, a container with less of everything).
if (args is not ["export", ..]) { CultureInfo.CurrentCulture = CultureInfo.InvariantCulture; }
Dictionary<string, Func<Task>> jobs = new()
{
    ["bundle"] = Bundle.Run,                // a week of log lines, a photo of a screen, and a file that may leave the house
    ["clocks"] = Clocks.Run,                // two logs, two clocks: which was first, the question or the answer?
    ["narrow"] = Narrow.Run,                // 32 differences between their machine and yours: which two are it?
    ["export"] = Narrow.Export,             // the program that "narrow" starts again and again
    ["cultures"] = Cultures.Run,            // ten lines of code in every country and language
    ["hang"] = Hang.Run, ["repaired"] = Hang.Repaired,                    // a program that stands still, to be looked at from outside (lab.sh dump)
    ["lines"] = Lines.Run,                  // from an address in a stack trace to a line of code (lab.sh symbols)
    ["sql"] = Sql.Run,                      // dates and capital letters on somebody else's SQL Server (SQL=...)
    ["setup"] = Slow.Setup, ["slow"] = Slow.Run,   // one page, 401 questions, and a way that gets longer (lab.sh slow)
    ["measure"] = Yardstick.Run, ["names"] = Yardstick.NameServer,   // eight numbers in ten seconds, here and in a container that has less of everything (lab.sh measure)
    ["days"] = Days.Run, ["days-server"] = Days.Serve,   // a day that's picked in India and kept in Germany (days.mjs with real browsers)
    ["wire"] = Wire.Run,                    // a long line between a program and its database (WIRE="port host port ms")
};
foreach (var job in args) { if (job != "export") { Console.WriteLine($"\n== {job}"); } await jobs[job](); }
