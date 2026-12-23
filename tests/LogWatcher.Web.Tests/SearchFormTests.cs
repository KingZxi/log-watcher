using LogWatcher.Core;
using LogWatcher.Storage;
using Microsoft.Extensions.Time.Testing;

namespace LogWatcher.Web.Tests;

public sealed class SearchFormTests
{
    private static readonly DateTimeOffset Now = new(2026, 7, 15, 12, 0, 0, TimeSpan.Zero);
    private readonly FakeTimeProvider _clock = new(Now);

    [Fact]
    public void EmptyForm_SearchesTheLast24Hours()
    {
        // Sending the form without filling it in puts empty values in the address
        var empty = new SearchForm { Range = "", From = "", To = "", Source = "", Level = "", Text = " ", Before = "" };

        Assert.Equal(new LogQuery(Now.AddHours(-24), Now), CreateQuery(new SearchForm()));
        Assert.Equal(new LogQuery(Now.AddHours(-24), Now), CreateQuery(empty));
    }

    [Fact]
    public void FilledInForm_UsesEveryFilter()
    {
        var position = new LogPosition(Now.AddMinutes(-1).AddMicroseconds(1), Guid.CreateVersion7());

        var query = CreateQuery(new SearchForm
        {
            Range = "1h",
            Source = "trimmer",
            Level = "Warning",
            Text = " time\0 out ",
            Before = SearchForm.FormatPosition(position),
        });

        Assert.Equal(
            new LogQuery(Now.AddHours(-1), Now, "trimmer", LogSeverity.Warning, "time out", position), query);
    }

    [Fact]
    public void CustomRange_IsInTheLocalTimeZone()
    {
        _clock.SetLocalTimeZone(TimeZoneInfo.FindSystemTimeZoneById("Europe/London"));
        var form = new SearchForm { Range = "custom", From = "2026-01-10T09:00", To = "2026-07-10T09:00:30" };

        var query = CreateQuery(form);

        // London is an hour ahead of UTC in summer
        Assert.Equal(new DateTimeOffset(2026, 1, 10, 9, 0, 0, TimeSpan.Zero), query.From);
        Assert.Equal(new DateTimeOffset(2026, 7, 10, 8, 0, 30, TimeSpan.Zero), query.To);
    }

    [Fact]
    public void CustomRange_CanBeOpenOnBothSides()
    {
        var query = CreateQuery(new SearchForm { Range = "custom", To = "2026-07-10T09:00" });
        Assert.Equal(DateTimeOffset.UnixEpoch, query.From);

        query = CreateQuery(new SearchForm { Range = "custom", From = "2026-07-10T09:00" });
        Assert.Equal(Now, query.To);
    }

    public static TheoryData<SearchForm, string> Mistakes => new()
    {
        { new SearchForm { Text = "ab" }, "at least 3 characters" },
        { new SearchForm { Text = " ab " }, "at least 3 characters" },
        { new SearchForm { Text = "ab\0" }, "at least 3 characters" },
        { new SearchForm { Level = "Loud" }, "no level called \"Loud\"" },
        { new SearchForm { Level = "4" }, "no level called \"4\"" },
        { new SearchForm { Range = "2y" }, "no time range called \"2y\"" },
        { new SearchForm { Range = "custom", From = "yesterday" }, "as a date and a time" },
        { new SearchForm { Range = "custom", To = "9999-12-31T23:59" }, "as a date and a time" },
        { new SearchForm { Range = "custom", From = "2026-07-10T09:00", To = "2026-07-10T09:00" }, "before the end" },
        { new SearchForm { Before = "2026-07-10" }, "link is incomplete" },
        { new SearchForm { Before = "yesterday_01981000-0000-7000-8000-000000000000" }, "link is incomplete" },
        { new SearchForm { Before = "2026-07-10T09:00:00.0000000Z_1" }, "link is incomplete" },
    };

    [Theory]
    [MemberData(nameof(Mistakes))]
    public void Mistake_IsExplained(SearchForm form, string expected)
    {
        Assert.False(form.TryCreateQuery(_clock, out _, out var problem));
        Assert.Contains(expected, problem, StringComparison.Ordinal);
    }

    private LogQuery CreateQuery(SearchForm form)
    {
        Assert.True(form.TryCreateQuery(_clock, out var query, out var problem), problem);
        return query;
    }
}
