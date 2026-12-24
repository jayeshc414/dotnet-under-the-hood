namespace UnderTheHood.Services;

/// <summary>Line icons for simulation zones and actors, drawn for this site on a 24x24 grid (stroked, no fill).</summary>
public static class SimIcons
{
    private static readonly Dictionary<string, string> Paths = new(StringComparer.Ordinal)
    {
        // people and clients
        ["user"] = "M12 12a4 4 0 1 0 0-8 4 4 0 0 0 0 8zM4 21c0-4 3.6-6.5 8-6.5s8 2.5 8 6.5",
        ["browser"] = "M3 5h18v14H3zM3 9h18M6 7h.01M8.5 7h.01",
        ["attacker"] = "M12 3c-4.500 0-7 3.500-7 8v3l2.500 2L9 21h6l1.500-5 2.500-2v-3c0-4.500-2.500-8-7-8zM8.500 11.500l2.500 1M15.500 11.500l-2.500 1",
        ["badge"] = "M5 4h14v16H5zM12 12a2.500 2.500 0 1 0 0-5 2.500 2.500 0 0 0 0 5zM8.500 17c.400-2 1.800-3 3.500-3s3.100 1 3.500 3",
        // servers and stores
        ["server"] = "M4 4h16v6H4zM4 14h16v6H4zM8 7h.01M8 17h.01M12 7h4M12 17h4",
        ["db"] = "M4 6c0-1.700 3.600-3 8-3s8 1.300 8 3-3.600 3-8 3-8-1.300-8-3zM4 6v12c0 1.700 3.600 3 8 3s8-1.300 8-3V6M4 12c0 1.700 3.600 3 8 3s8-1.300 8-3",
        ["cache"] = "M13 2L5 13.500h6L10 22l9-12.500h-6.500z",
        ["cloud"] = "M7 18h10a4 4 0 0 0 .600-8A6 6 0 0 0 6.200 11 3.600 3.600 0 0 0 7 18z",
        ["disk"] = "M4 4h13l3 3v13H4zM8 4v5h8V4M8 20v-6h8v6",
        ["table"] = "M3 5h18v14H3zM3 10h18M3 14.500h18M9 10v9",
        ["tree"] = "M9 3h6v4H9zM3 17h5v4H3zM9.500 17h5v4h-5zM16 17h5v4h-5zM12 7v10M5.500 17v-5h13v5",
        // messaging
        ["queue"] = "M3 8h4.500v8H3zM9.750 8h4.500v8h-4.500zM16.500 8H21v8h-4.500z",
        ["exchange"] = "M3 12h8l7-7M11 12h10M11 12l7 7M14 5h4v4M18.500 9.500L21 12l-2.500 2.500M14 19h4v-4",
        ["partitions"] = "M3 6h18M3 12h18M3 18h18M8 4v4M15 10v4M11 16v4",
        ["mail"] = "M3 6h18v12H3zM3 7l9 7 9-7",
        ["bell"] = "M6 17v-6a6 6 0 0 1 12 0v6l1.500 2h-15zM10 21.500h4",
        // the runtime
        ["gear"] = "M12 15a3 3 0 1 0 0-6 3 3 0 0 0 0 6zM12 18.500a6.500 6.500 0 1 0 0-13 6.500 6.500 0 0 0 0 13zM12 2.500v3M12 18.500v3M2.500 12h3M18.500 12h3M5.300 5.300l2.100 2.100M16.600 16.600l2.100 2.100M5.300 18.700l2.100-2.100M16.600 7.400l2.100-2.100",
        ["thread"] = "M3 8c4.500 0 4.500 4 9 4s4.500-4 9-4M3 14c4.500 0 4.500 4 9 4s4.500-4 9-4",
        ["cpu"] = "M7 7h10v10H7zM10 10h4v4h-4zM9 3v4M15 3v4M9 17v4M15 17v4M3 9h4M3 15h4M17 9h4M17 15h4",
        ["memory"] = "M3 7h18v9H3zM7 10v3M11 10v3M15 10v3M6 16v3M10 16v3M14 16v3M18 16v3",
        ["heap"] = "M3 14h8v7H3zM13 14h8v7h-8zM8 4h8v7H8z",
        ["layers"] = "M12 4l8 4-8 4-8-4zM4 12l8 4 8-4M4 16l8 4 8-4",
        ["code"] = "M8 8l-4 4 4 4M16 8l4 4-4 4M14 5l-4 14",
        ["terminal"] = "M3 5h18v14H3zM7 9l3 3-3 3M12.500 15h4",
        ["filter"] = "M3 5h18l-7 8v6l-4 2v-8z",
        ["trash"] = "M4 7h16M9 7V4h6v3M6.500 7l1 13h9l1-13M10 11v5M14 11v5",
        ["root"] = "M12 3v10M12 13l-6 7M12 13l6 7M12 13v8M8 3h8",
        // time, money and things
        ["clock"] = "M12 20.500a8.500 8.500 0 1 0 0-17 8.500 8.500 0 0 0 0 17zM12 7.500V12l3 2",
        ["gauge"] = "M4 17a8 8 0 0 1 16 0M12 17l4-5",
        ["money"] = "M3 6h18v12H3zM12 15a3 3 0 1 0 0-6 3 3 0 0 0 0 6zM6 9.500v5M18 9.500v5",
        ["card"] = "M3 6h18v12H3zM3 10h18M6 15h4",
        ["cart"] = "M3 4h3l2.500 11H18l2-8H7M9.500 20.200a1.300 1.300 0 1 0 0-2.600 1.300 1.300 0 0 0 0 2.600zM16.500 20.200a1.300 1.300 0 1 0 0-2.600 1.300 1.300 0 0 0 0 2.600z",
        ["box"] = "M12 3l8 4.500v9L12 21l-8-4.500v-9zM4 7.500l8 4.500 8-4.500M12 12v9",
        ["truck"] = "M2 6h12v11H2zM14 10h4l4 4v3h-8zM6.500 19.500a2 2 0 1 0 0-4 2 2 0 0 0 0 4zM17.500 19.500a2 2 0 1 0 0-4 2 2 0 0 0 0 4z",
        ["doc"] = "M6 3h8l4 4v14H6zM14 3v4h4M9 12h6M9 16h6",
        // safety
        ["lock"] = "M6 11h12v10H6zM8.500 11V7.500a3.500 3.500 0 0 1 7 0V11M12 15v2.500",
        ["key"] = "M8 16a4.500 4.500 0 1 0 0-9 4.500 4.500 0 0 0 0 9zM12.500 11.500H21M18 11.500V15M21 11.500v2.500",
        ["shield"] = "M12 3l8 3v6c0 4.500-3.200 7.800-8 9-4.800-1.200-8-4.500-8-9V6zM8.500 12l2.500 2.500 4.500-5",
        ["alert"] = "M12 3l9.500 17h-19zM12 10v4M12 17.500v.01",
        ["check"] = "M5 12.500l4.500 4.500L19 7.500",
        ["stop"] = "M12 21a9 9 0 1 0 0-18 9 9 0 0 0 0 18zM5.700 5.700l12.600 12.600",
        // the network
        ["plug"] = "M9 3v5M15 3v5M6 8h12v3a6 6 0 0 1-12 0zM12 17v4",
        ["refresh"] = "M4 12a8 8 0 0 1 13.700-5.600L20 8M20 4v4h-4M20 12a8 8 0 0 1-13.700 5.600L4 16M4 20v-4h4",
        ["flag"] = "M5 21V4M5 4h12l-2.500 4L17 12H5",
    };

    public static bool Has(string name) => Paths.ContainsKey(name);

    public static IReadOnlyCollection<string> Names => Paths.Keys;

    /// <summary>The path data for an icon, or null when there is none by that name.</summary>
    public static string? PathFor(string name) => Paths.GetValueOrDefault(name);
}
