using Microsoft.JSInterop;

namespace UnderTheHood.Services;

/// <summary>
/// The browser's clock. The site is built without time zone data to keep the download small, so it asks the browser
/// how far the learner is from UTC. Without that, "tomorrow" would start at midnight in Greenwich for everyone.
/// </summary>
public sealed class BrowserClock : TimeProvider
{
    private TimeZoneInfo _zone = TimeZoneInfo.Utc;

    public override TimeZoneInfo LocalTimeZone => _zone;

    public void SetOffset(int minutesFromUtc)
    {
        if (Math.Abs(minutesFromUtc) <= 14 * 60)
        {
            _zone = TimeZoneInfo.CreateCustomTimeZone("browser", TimeSpan.FromMinutes(minutesFromUtc), null, null);
        }
    }

    public async Task SyncAsync(IJSRuntime js)
    {
        try
        {
            SetOffset(await js.InvokeAsync<int>("uth.utcOffset"));
        }
        catch (JSException)
        {
            // UTC days are good enough if the browser won't tell.
        }
    }
}
