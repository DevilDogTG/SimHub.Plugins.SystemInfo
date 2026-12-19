using DevDogs.SystemInfo.Core.Publishing;

namespace DevDogs.SystemInfo.Core.Tests.Publishing;

public class PeakScaleTests
{
    private static readonly TimeSpan Minute = TimeSpan.FromSeconds(60);
    private static TimeSpan At(double seconds) => TimeSpan.FromSeconds(seconds);

    [Theory]
    [InlineData(1, 1)]
    [InlineData(1.01, 2)]
    [InlineData(2, 2)]
    [InlineData(3, 5)]
    [InlineData(5, 5)]
    [InlineData(7.5, 10)]
    [InlineData(42, 50)]
    [InlineData(120, 200)]
    [InlineData(999.9, 1000)]
    [InlineData(1000, 1000)]
    [InlineData(2400, 5000)]
    public void Rounds_up_to_one_two_or_five_times_a_power_of_ten(double value, double expected)
    {
        Assert.Equal(expected, PeakScale.NiceCeiling(value));
    }

    [Fact]
    public void Idle_traffic_stays_at_the_minimum()
    {
        Assert.Equal(1, new PeakScale(Minute, minimum: 1).Add(At(0), 0.02));
    }

    [Fact]
    public void Rises_at_once_and_falls_only_when_the_peak_is_a_window_old()
    {
        var scale = new PeakScale(Minute, minimum: 1);

        Assert.Equal(5, scale.Add(At(0), 3));
        Assert.Equal(50, scale.Add(At(2), 42));
        Assert.Equal(50, scale.Add(At(30), 3));
        Assert.Equal(50, scale.Add(At(61.9), 3));
        Assert.Equal(5, scale.Add(At(62), 3));
    }

    [Fact]
    public void Reset_forgets_the_old_peak()
    {
        var scale = new PeakScale(Minute, minimum: 1);
        scale.Add(At(0), 900);

        scale.Reset();

        Assert.Equal(2, scale.Add(At(1), 1.5));
    }
}
