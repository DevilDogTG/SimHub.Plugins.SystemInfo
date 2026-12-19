using System;
using System.Collections.Generic;
using System.Linq;

namespace DevDogs.SystemInfo.Core.Publishing;

/// <summary>
/// Top of a chart range that several lines share (ADR-0005): the highest value seen within the window, rounded up to
/// 1, 2 or 5 x 10^n and never below the minimum. It rises at once and falls only once the peak has left the window.
/// Not thread-safe: fed from the monitor's tick thread.
/// </summary>
public sealed class PeakScale
{
    private static readonly double[] Steps = [1, 2, 5, 10];

    private readonly TimeSpan _window;
    private readonly double _minimum;
    private readonly List<(TimeSpan At, double Value)> _samples = [];

    public PeakScale(TimeSpan window, double minimum)
    {
        if (window <= TimeSpan.Zero) throw new ArgumentOutOfRangeException(nameof(window), window, "Must be positive.");
        if (!(minimum > 0)) throw new ArgumentOutOfRangeException(nameof(minimum), minimum, "Must be positive.");
        _window = window;
        _minimum = minimum;
    }

    /// <summary>Records a value seen at <paramref name="now"/> and returns the scale.</summary>
    public double Add(TimeSpan now, double value)
    {
        _samples.RemoveAll(s => now - s.At >= _window);
        _samples.Add((now, value));
        return NiceCeiling(Math.Max(_minimum, _samples.Max(s => s.Value)));
    }

    /// <summary>Forgets every sample, e.g. when HWiNFO disconnects.</summary>
    public void Reset() => _samples.Clear();

    /// <summary>The smallest of 1, 2 or 5 x 10^n that is at least <paramref name="value"/> (a positive number).</summary>
    public static double NiceCeiling(double value)
    {
        var magnitude = Math.Pow(10, Math.Floor(Math.Log10(value)));
        // Log10 can land just under a power of ten (999.99... for 1000), so 10 x magnitude closes the gap.
        return Steps.Select(step => step * magnitude).First(top => top >= value);
    }
}
