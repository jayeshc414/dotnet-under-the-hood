using UnderTheHood.Models;
using UnderTheHood.Services;

namespace UnderTheHood.Tests;

public class ReviewScheduleTests
{
    private static readonly TimeSpan India = TimeSpan.FromHours(5.5);
    private static readonly DateTimeOffset Monday = new(2026, 3, 2, 9, 0, 0, India);

    private static int DaysUntilDue(DrillMark mark, DateTimeOffset now) =>
        ReviewSchedule.Due(mark, India).DayNumber - ReviewSchedule.DayOf(now, India).DayNumber;

    [Fact]
    public void Knowing_it_each_time_makes_the_gaps_longer()
    {
        DrillMark? mark = null;
        var now = Monday;
        var gaps = new List<int>();
        for (var i = 0; i < 6; i++)
        {
            mark = ReviewSchedule.Next(mark, DrillMark.Knew, now, India);
            gaps.Add(DaysUntilDue(mark, now));
            now = now.AddDays(gaps[^1]);
        }
        Assert.Equal([7, 16, 35, 90, 90, 90], gaps);
    }

    [Fact]
    public void Again_starts_over_with_tomorrow()
    {
        var known = new DrillMark { Mark = DrillMark.Knew, UpdatedAt = Monday.AddDays(-35), Gap = 4, IfKnown = 4 };
        var again = ReviewSchedule.Next(known, DrillMark.Again, Monday, India);
        Assert.Equal(1, DaysUntilDue(again, Monday));

        var next = ReviewSchedule.Next(again, DrillMark.Knew, Monday.AddDays(1), India);
        Assert.Equal(3, DaysUntilDue(next, Monday.AddDays(1)));
        next = ReviewSchedule.Next(next, DrillMark.Knew, Monday.AddDays(4), India);
        Assert.Equal(7, DaysUntilDue(next, Monday.AddDays(4)));
    }

    [Fact]
    public void Knowing_it_before_it_is_due_keeps_the_gap()
    {
        var mark = ReviewSchedule.Next(null, DrillMark.Knew, Monday, India);              // due in 7 days
        var early = ReviewSchedule.Next(mark, DrillMark.Knew, Monday.AddDays(2), India);
        Assert.Equal(7, DaysUntilDue(early, Monday.AddDays(2)));
    }

    [Fact]
    public void Changing_the_mark_on_the_same_day_counts_as_one_review()
    {
        var due = new DrillMark { Mark = DrillMark.Knew, UpdatedAt = Monday.AddDays(-7), Gap = 2, IfKnown = 2 };
        var first = ReviewSchedule.Next(due, DrillMark.Knew, Monday, India);
        Assert.Equal(16, DaysUntilDue(first, Monday));

        var again = ReviewSchedule.Next(first, DrillMark.Again, Monday.AddMinutes(1), India);
        Assert.Equal(1, DaysUntilDue(again, Monday));
        var back = ReviewSchedule.Next(again, DrillMark.Knew, Monday.AddMinutes(2), India);
        Assert.Equal(16, DaysUntilDue(back, Monday));
    }

    [Theory]
    [InlineData(DrillMark.Again, 1)]
    [InlineData(DrillMark.Knew, 7)]
    public void Marks_from_before_the_schedule_get_a_date(string mark, int days) =>
        Assert.Equal(days, DaysUntilDue(new DrillMark { Mark = mark, UpdatedAt = Monday }, Monday));

    [Fact]
    public void A_mark_without_a_date_or_with_a_wild_gap_is_still_usable()
    {
        Assert.Equal(DateOnly.MinValue, ReviewSchedule.Due(new DrillMark { Mark = DrillMark.Again }, India));
        Assert.Equal(90, DaysUntilDue(new DrillMark { Mark = DrillMark.Knew, UpdatedAt = Monday, Gap = 99 }, Monday));
        Assert.Equal(1, DaysUntilDue(new DrillMark { Mark = DrillMark.Knew, UpdatedAt = Monday, Gap = -5 }, Monday));
    }

    [Fact]
    public void Days_change_at_the_learners_midnight()
    {
        var lateEvening = new DateTimeOffset(2026, 3, 2, 23, 50, 0, India);               // 18:20 UTC
        var afterMidnight = lateEvening.AddMinutes(20);
        var mark = ReviewSchedule.Next(null, DrillMark.Again, lateEvening, India);
        Assert.Equal(new DateOnly(2026, 3, 3), ReviewSchedule.Due(mark, India));
        Assert.Equal(new DateOnly(2026, 3, 3), ReviewSchedule.DayOf(afterMidnight, India));
        Assert.Equal(new DateOnly(2026, 3, 2), ReviewSchedule.DayOf(afterMidnight, TimeSpan.Zero));
    }

    [Theory]
    [InlineData(-3, "today")]
    [InlineData(0, "today")]
    [InlineData(1, "tomorrow")]
    [InlineData(16, "in 16 days")]
    public void When_reads_naturally(int days, string expected)
    {
        var today = new DateOnly(2026, 3, 2);
        Assert.Equal(expected, ReviewSchedule.When(today.AddDays(days), today));
    }
}
