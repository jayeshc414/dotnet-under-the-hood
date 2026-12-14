using Microsoft.AspNetCore.Components;
using Microsoft.JSInterop;

namespace UnderTheHood.Services;

/// <summary>Moves between hash routes such as <c>#/clr-basics/3</c>.</summary>
public interface INavigator
{
    void Go(string hash, bool replace = false);
}

/// <summary>
/// Changes <c>location.hash</c> in the browser. Blazor's <c>NavigateTo</c> treats a hash-only change as
/// in-page scrolling and does not raise <c>LocationChanged</c>, but a real hash change does (through popstate),
/// so back/forward buttons, links and code all take the same path.
/// </summary>
public sealed class BrowserNavigator(IJSRuntime js, NavigationManager nav) : INavigator
{
    public void Go(string hash, bool replace = false)
    {
        if (js is IJSInProcessRuntime inProcess)
        {
            inProcess.InvokeVoid("uth.go", hash, replace);
        }
        else
        {
            nav.NavigateTo(hash, replace: replace);
        }
    }
}

/// <summary>Uses <see cref="NavigationManager"/> directly. Used by tests.</summary>
public sealed class NavigationManagerNavigator(NavigationManager nav) : INavigator
{
    public void Go(string hash, bool replace = false) => nav.NavigateTo(hash, replace: replace);
}
