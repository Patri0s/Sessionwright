using Xunit;

namespace Sessionwright.Tests;

/// <summary>The connection history's lengths, as its window and the recent cards show them.</summary>
public class HistoryTests
{
    [Theory]
    [InlineData(0, "< 1 min")]
    [InlineData(59, "< 1 min")]
    [InlineData(60, "1 min")]
    [InlineData(59 * 60 + 59, "59 min")]
    [InlineData(3600, "1 h 0 min")]
    [InlineData(2 * 3600 + 10 * 60 + 30, "2 h 10 min")]
    [InlineData(26 * 3600, "26 h 0 min")]
    public void ALengthReadsInHoursAndMinutes(int seconds, string expected) =>
        Assert.Equal(expected, History.Duration(TimeSpan.FromSeconds(seconds)));
}
