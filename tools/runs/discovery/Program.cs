// The first weeks at a customer, as numbers. The wholesaler and its data are made up (always the same, thanks to a fixed seed);
// what is done with them is real: queries, calls, simulated projects, git.
var jobs = args.Length > 0 ? args : ["claims", "look", "peak", "risks", "order", "spike", "estimate", "dial", "parallel", "forecast", "branches"];
foreach (var job in jobs)
{
    Console.WriteLine($"\n== {job}");
    switch (job)
    {
        case "claims": Claims.Run(); break;
        case "peak": Claims.Peak(); break;
        case "look": FirstLook.Run(); break;
        case "risks": Plans.Risks(); break;
        case "order": Plans.Order(); break;
        case "wishes": Plans.Wishes(); break;
        case "spike": await Spike.Run(); break;
        case "doc": await Spike.Doc(); break;
        case "fair": Estimates.Fair(); break;
        case "estimate": Estimates.Run(); break;
        case "dial": Estimates.Dial(); break;
        case "parallel": Estimates.Parallel(); break;
        case "forecast": Estimates.Forecast(); break;
        case "branches": Branches.Run(); break;
        default: Console.WriteLine("unknown job"); break;
    }
}
