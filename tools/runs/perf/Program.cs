// The programs behind the module "Performance and production debugging". See run.py, which starts them and attaches the tools.
using PerfLab;

ThreadPool.SetMinThreads(Environment.ProcessorCount, Environment.ProcessorCount);
await (args switch
{
    ["serve", ..] => Shop.RunAsync(args[1..]),          // a small shop with illnesses that can be asked for by path
    ["load", ..] => Load.RunAsync(args[1..]),           // callers: load closed|open url …
    ["locks"] => Hang.LocksAsync(), ["newlocks"] => Hang.NewLocksAsync(), ["forgotten"] => Hang.ForgottenAsync(), ["secrets"] => Local.SecretsAsync(),
    ["allocs"] => Task.Run(Local.Allocs), ["pool"] => Task.Run(Local.Pool), ["truth"] => Task.Run(Order.Truth), ["suspects"] => Task.Run(Local.Suspects), ["percentiles"] => Task.Run(Local.Percentiles), ["tail"] => Task.Run(Local.Tail), ["noise"] => Task.Run(Local.Noise),
    ["fill", var kind] => Task.Run(() => Local.Fill(kind)), ["crash"] => Task.Run(Local.Crash),
    _ => Task.Run(() => Console.WriteLine("serve | load | locks | forgotten | secrets | allocs | pool | percentiles | tail | noise | fill managed|native | crash")),
});
