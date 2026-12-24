namespace BlazorWeb.Client;

/// <summary>Registered as a singleton: one for everybody on this server, or one for the tab in WebAssembly.</summary>
public class SharedBasket { public int Items { get; set; } }

/// <summary>Registered as scoped: one for each open page.</summary>
public class OwnBasket { public int Items { get; set; } }
