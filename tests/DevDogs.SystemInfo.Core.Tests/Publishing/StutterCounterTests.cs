using DevDogs.SystemInfo.Core.Publishing;

namespace DevDogs.SystemInfo.Core.Tests.Publishing;

public class StutterCounterTests
{
    private static readonly TimeSpan Minute = TimeSpan.FromSeconds(60);
    private static TimeSpan At(double seconds) => TimeSpan.FromSeconds(seconds);

    [Theory]
    [InlineData(50.0, 25.0, true)]   // slowest frames 40 ms against 20 ms average: exactly twice
    [InlineData(50.0, 10.0, true)]
    [InlineData(50.0, 25.1, false)]
    [InlineData(40.0, 39.0, false)]  // smooth capped game
    [InlineData(0.0, 0.0, false)]    // RTSS hooked to nothing
    [InlineData(50.0, 0.0, false)]   // no low value yet
    [InlineData(null, 20.0, false)]
    [InlineData(50.0, null, false)]
    public void A_hitch_is_a_0_1_percent_low_at_half_the_average_or_less(double? fps, double? low01, bool expected)
    {
        Assert.Equal(expected, StutterCounter.IsHitch(fps, low01));
    }

    [Fact]
    public void Counts_hitches_until_they_are_a_window_old()
    {
        var counter = new StutterCounter(Minute);

        Assert.Equal(1, counter.Add(At(0), hitch: true));
        Assert.Equal(1, counter.Add(At(2), hitch: false));
        Assert.Equal(2, counter.Add(At(30), hitch: true));
        Assert.Equal(2, counter.Add(At(59.9), hitch: false));
        Assert.Equal(1, counter.Add(At(60), hitch: false));
        Assert.Equal(0, counter.Add(At(90), hitch: false));
    }

    [Fact]
    public void Reset_forgets_every_hitch()
    {
        var counter = new StutterCounter(Minute);
        counter.Add(At(0), hitch: true);

        counter.Reset();

        Assert.Equal(0, counter.Add(At(1), hitch: false));
    }
}
