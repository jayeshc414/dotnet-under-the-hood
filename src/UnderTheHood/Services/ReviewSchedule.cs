using UnderTheHood.Models;

namespace UnderTheHood.Services;

/// <summary>
/// When a practice item comes back. "Again" starts over with a gap of one day. "Knew it", on a day when the item is
/// due, moves on to the next and longer gap. Something you knew at first sight skips the two shortest gaps.
/// </summary>
public static class ReviewSchedule
{
    public static readonly IReadOnlyList<int> GapDays = [1, 3, 7, 16, 35, 90];

    /// <summary>The gap for an item that was known the first time it was asked.</summary>
    public const int FirstKnown = 2;

    /// <summary>The learner's calendar day at a moment; <paramref name="offset"/> is their distance from UTC.</summary>
    public static DateOnly DayOf(DateTimeOffset moment, TimeSpan offset) => DateOnly.FromDateTime(moment.ToOffset(offset).DateTime);

    public static int GapOf(DrillMark mark) =>
        Math.Clamp(mark.Gap ?? (mark.Mark == DrillMark.Knew ? FirstKnown : 0), 0, GapDays.Count - 1);

    /// <summary>The first day on which a marked item is asked again.</summary>
    public static DateOnly Due(DrillMark mark, TimeSpan offset) =>
        mark.UpdatedAt is { } at ? DayOf(at, offset).AddDays(GapDays[GapOf(mark)]) : DateOnly.MinValue;

    /// <summary>The new state of an item after the learner marks it.</summary>
    public static DrillMark Next(DrillMark? old, string mark, DateTimeOffset now, TimeSpan offset)
    {
        var today = DayOf(now, offset);
        int ifKnown;
        if (old is null)
        {
            ifKnown = FirstKnown;
        }
        else if (old.IfKnown is { } sameDay && old.UpdatedAt is { } at && DayOf(at, offset) == today)
        {
            ifKnown = sameDay;   // a change of mind, not a second review
        }
        else
        {
            // Knowing it before it's due proves little, so the gap stays as it is.
            ifKnown = Math.Min(GapOf(old) + (today >= Due(old, offset) ? 1 : 0), GapDays.Count - 1);
        }
        return new DrillMark { Mark = mark, UpdatedAt = now, Gap = mark == DrillMark.Knew ? ifKnown : 0, IfKnown = ifKnown };
    }

    /// <summary>"tomorrow", "in 3 days"; "today" when it is due or overdue.</summary>
    public static string When(DateOnly due, DateOnly today) => (due.DayNumber - today.DayNumber) switch
    {
        <= 0 => "today",
        1 => "tomorrow",
        var days => $"in {days} days",
    };
}
