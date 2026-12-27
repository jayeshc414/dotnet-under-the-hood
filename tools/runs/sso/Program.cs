using System.Globalization;

// Their login, our app. The customers' identity providers, our portal and the browser are all in this program.
// dotnet run -c Release -- login | boss | rotate | saml | cookie | leave
CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
foreach (var job in args.Length == 0 ? ["login", "boss", "rotate", "saml", "cookie", "leave"] : args)
{
    Console.WriteLine($"\n== {job}");
    switch (job)
    {
        case "login": await Oidc.Login(); break;
        case "boss": await Oidc.Boss(); break;
        case "rotate": await Oidc.Rotate(); break;
        case "saml": Saml.Run(); break;
        case "cookie": await Cookies.Run(); break;       // the second half wants nginx
        case "leave": await Leave.Run(); break;
        default: Console.WriteLine($"don't know '{job}'"); break;
    }
}
