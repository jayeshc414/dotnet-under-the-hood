using System.Globalization;

// Webhooks, in and out. The sender and the receivers are all in this program and talk over HTTP on this machine.
// So that nobody has to wait: in "slow" and "onequeue", one second stands for ten.
// dotnet run -c Release -- sign | slow | memory | twice | order | parcel | old | days | onequeue | inside
CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
foreach (var job in args.Length == 0 ? ["sign", "slow", "memory", "twice", "order", "parcel", "old", "days", "onequeue", "inside"] : args)
{
    Console.WriteLine($"\n== {job}");
    switch (job)
    {
        case "sign": Signed.Run(); break;
        case "slow": await AnswerFirst.Run(); break;
        case "memory": await AnswerFirst.Memory(); break;
        case "twice": await Twice.Run(); break;
        case "order": await Reordered.Run(); break;
        case "parcel": await Parcel.Run(); break;
        case "old": Signed.Old(); break;
        case "days": Days.Run(); break;
        case "onequeue": await OneQueue.Run(); break;
        case "inside": await Inside.Run(); break;
        default: Console.WriteLine($"don't know '{job}'"); break;
    }
}
