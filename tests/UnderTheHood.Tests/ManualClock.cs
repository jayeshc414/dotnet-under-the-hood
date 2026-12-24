namespace UnderTheHood.Tests;

/// <summary>A clock that stands still until a test moves it. Its time zone is the offset of the start time.</summary>
public sealed class ManualClock(DateTimeOffset start) : TimeProvider
{
    private DateTimeOffset _now = start.ToUniversalTime();

    public override TimeZoneInfo LocalTimeZone { get; } = TimeZoneInfo.CreateCustomTimeZone("test", start.Offset, null, null);
    public override DateTimeOffset GetUtcNow() => _now;

    public void Advance(TimeSpan by) => _now += by;
    public void NextDay() => Advance(TimeSpan.FromDays(1));
}
