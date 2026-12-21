using Pikura.Core.Services;
using Xunit;

namespace Pikura.Avalonia.Tests;

public class ActivityStatsTests
{
    [Fact]
    public void Computes_Streaks_Ranges_And_Distributions()
    {
        var today = new DateOnly(2026, 11, 28);
        DateTime At(int daysAgo, int hour) => today.AddDays(-daysAgo).ToDateTime(new TimeOnly(hour, 0));
        var events = new List<ActivityEvent>
        {
            new(At(0, 18), ActivityKind.View), new(At(0, 18), ActivityKind.Download),
            new(At(1, 3), ActivityKind.ViewR18),
            new(At(2, 12), ActivityKind.View), new(At(2, 12), ActivityKind.View), new(At(2, 13), ActivityKind.View),
            new(At(10, 9), ActivityKind.View),
            new(At(11, 9), ActivityKind.View),
            new(At(12, 9), ActivityKind.View),
            new(At(13, 9), ActivityKind.View),
            new(At(0, 18), ActivityKind.Article),
        };
        var s = ActivityStats.Compute(events, today);
        Assert.Equal(11, s.Total);
        Assert.Equal(1, s.Articles);
        Assert.Equal(1, s.TodayArticles);
        Assert.Equal(1, s.TodayViews);
        Assert.Equal(1, s.ViewsR18);
        Assert.Equal(1, s.Downloads);
        Assert.Equal(3, s.Today);
        Assert.Equal(1, s.TodayDownloads);
        Assert.Equal(7, s.Past7);
        Assert.Equal(4, s.Prev7);
        Assert.Equal(3, s.CurrentStreak);
        Assert.Equal(4, s.LongestStreak);
        Assert.Equal(today, s.BusiestDay);
        Assert.Equal(3, s.BusiestDayCount);
        Assert.Equal(14, s.DaysTracked);
        Assert.Equal(7, s.ActiveDays);
        Assert.Equal(3, s.HoursAll[18]);
        Assert.Equal(1, s.HoursDownloads[18]);
        Assert.Equal(1, s.HoursViews[18]);
        Assert.Equal(3, s.Weekdays[(int)today.DayOfWeek]);
    }

    [Fact]
    public void Streak_Counts_From_Yesterday_When_Nothing_Today()
    {
        var today = new DateOnly(2026, 11, 28);
        var s = ActivityStats.Compute([new(today.AddDays(-1).ToDateTime(TimeOnly.MinValue), ActivityKind.View)], today);
        Assert.Equal(1, s.CurrentStreak);
        Assert.Equal(0, s.Today);
    }

    [Fact]
    public void Timeline_Buckets_By_Day_Week_And_Month()
    {
        var today = new DateOnly(2026, 11, 28); // Saturday
        ActivityEvent E(DateOnly d) => new(d.ToDateTime(new TimeOnly(12, 0)), ActivityKind.View);
        var events = new[] { E(today), E(today), E(today.AddDays(-1)), E(today.AddDays(-6)), E(today.AddDays(-7)), E(new DateOnly(2026, 6, 3)) };

        var days = ActivityStats.Timeline(events, today, TimelineUnit.Day, 7);
        Assert.Equal(today.AddDays(-6), days[0].Start);
        Assert.Equal(new[] { 1, 0, 0, 0, 0, 1, 2 }, days.Select(d => d.Count));

        var weeks = ActivityStats.Timeline(events, today, TimelineUnit.Week, 2);
        Assert.Equal(new DateOnly(2026, 11, 16), weeks[0].Start);
        Assert.Equal(new[] { 2, 3 }, weeks.Select(d => d.Count));

        var months = ActivityStats.Timeline(events, today, TimelineUnit.Month, 6);
        Assert.Equal(new DateOnly(2026, 6, 1), months[0].Start);
        Assert.Equal(new[] { 1, 0, 0, 0, 0, 5 }, months.Select(d => d.Count));
    }

    [Fact]
    public void Novels_Are_Counted_Separately_And_Not_As_Views()
    {
        var today = new DateOnly(2026, 11, 28);
        var at = today.ToDateTime(new TimeOnly(21, 0));
        var stats = ActivityStats.Compute([new(at, ActivityKind.Novel), new(at, ActivityKind.Novel), new(at, ActivityKind.View)], today);
        Assert.Equal(2, stats.Novels);
        Assert.Equal(2, stats.TodayNovels);
        Assert.Equal(3, stats.Total);
        Assert.Equal(1, stats.HoursViews[21]);
        Assert.Equal(3, stats.HoursAll[21]);
    }

    [Fact]
    public void Manga_Is_Counted_Separately_From_Other_Views()
    {
        var today = new DateOnly(2026, 11, 28);
        var at = today.ToDateTime(new TimeOnly(20, 0));
        var stats = ActivityStats.Compute([new(at, ActivityKind.Manga), new(at, ActivityKind.Manga), new(at, ActivityKind.View)], today);
        Assert.Equal(2, stats.Manga);
        Assert.Equal(2, stats.TodayManga);
        Assert.Equal(1, stats.Views);
        Assert.Equal(3, stats.TodayViews);
        Assert.Equal(3, stats.HoursViews[20]);
    }

    [Fact]
    public void Ugoira_Is_Counted_Separately_From_Other_Views()
    {
        var today = new DateOnly(2026, 11, 28);
        var at = today.ToDateTime(new TimeOnly(9, 0));
        var stats = ActivityStats.Compute([new(at, ActivityKind.Ugoira), new(at, ActivityKind.Manga), new(at, ActivityKind.ViewR18)], today);
        Assert.Equal(1, stats.Ugoira);
        Assert.Equal(1, stats.TodayUgoira);
        Assert.Equal(1, stats.Manga);
        Assert.Equal(1, stats.ViewsR18);
        Assert.Equal(3, stats.TodayViews);
        Assert.Equal(3, stats.HoursViews[9]);
    }

    [Fact]
    public void Feature_Activities_Are_Counted_Separately_And_In_Total()
    {
        var today = new DateOnly(2026, 11, 28);
        var at = today.ToDateTime(new TimeOnly(15, 0));
        var events = new ActivityEvent[]
        {
            new(at, ActivityKind.Dic),
            new(at, ActivityKind.Dic),
            new(at, ActivityKind.Collage),
            new(at, ActivityKind.Collection),
            new(at, ActivityKind.Hoshi),
            new(at, ActivityKind.Translation),
            new(at, ActivityKind.Search),
            new(at, ActivityKind.Search),
            new(at, ActivityKind.Search),
        };
        var stats = ActivityStats.Compute(events, today);
        Assert.Equal(9, stats.Total);
        Assert.Equal(2, stats.Dic);
        Assert.Equal(2, stats.TodayDic);
        Assert.Equal(1, stats.Collages);
        Assert.Equal(1, stats.TodayCollages);
        Assert.Equal(1, stats.Collections);
        Assert.Equal(1, stats.TodayCollections);
        Assert.Equal(1, stats.Hoshi);
        Assert.Equal(1, stats.TodayHoshi);
        Assert.Equal(1, stats.Translations);
        Assert.Equal(1, stats.TodayTranslations);
        Assert.Equal(3, stats.Searches);
        Assert.Equal(3, stats.TodaySearches);
        Assert.Equal(0, stats.TodayViews);
        Assert.Equal(9, stats.HoursAll[15]);
    }

    [Fact]
    public void FeatureActivityLog_Persists_And_Reloads_Entries()
    {
        var path = Path.Combine(Path.GetTempPath(), $"pikura-feature-log-{Guid.NewGuid():N}.json");
        try
        {
            var log = new FeatureActivityLog(path);
            log.Record(ActivityKind.Collage, "Birthday Collection");
            log.Record(ActivityKind.Dic, "初音ミク");

            var reloaded = new FeatureActivityLog(path);
            var all = reloaded.GetAll();
            Assert.Equal(2, all.Count);
            Assert.Equal(ActivityKind.Collage, all[0].Kind);
            Assert.Equal("Birthday Collection", all[0].Label);
            Assert.Equal(ActivityKind.Dic, all[1].Kind);
            Assert.Equal("初音ミク", all[1].Label);
        }
        finally
        {
            if (File.Exists(path)) File.Delete(path);
        }
    }
}
