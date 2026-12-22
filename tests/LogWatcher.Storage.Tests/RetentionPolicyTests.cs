using System.Globalization;

namespace LogWatcher.Storage.Tests;

public sealed class RetentionPolicyTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 22, 9, 30, 0, TimeSpan.Zero);

    [Fact]
    public void GetOldestDay_CountsBackFromTheCurrentUtcDay()
    {
        // 01:00 on the 23rd in Auckland is still the 22nd in UTC
        var now = new DateTimeOffset(2026, 12, 23, 1, 0, 0, TimeSpan.FromHours(13));

        Assert.Equal(new DateOnly(2026, 12, 8), new RetentionPolicy(DaysToKeep: 14).GetOldestDay(now));
    }

    [Theory]
    [InlineData("2026-12-07T23:59:59.9999999Z", false)]
    [InlineData("2026-12-08T00:00:00Z", true)]
    [InlineData("2026-12-22T09:30:00Z", true)]
    [InlineData("2026-12-23T23:59:59.9999999Z", true)]
    [InlineData("2026-12-24T00:00:00Z", false)]
    [InlineData("2026-12-24T01:00:00+02:00", true)]
    public void Covers_FromTheOldestDayToTheEndOfTomorrow(string timestamp, bool expected)
    {
        var parsed = DateTimeOffset.Parse(timestamp, CultureInfo.InvariantCulture);

        Assert.Equal(expected, new RetentionPolicy(DaysToKeep: 14).Covers(parsed, Now));
    }
}
