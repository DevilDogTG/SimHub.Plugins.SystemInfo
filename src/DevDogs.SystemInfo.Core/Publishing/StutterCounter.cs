using System;
using System.Collections.Generic;

namespace DevDogs.SystemInfo.Core.Publishing;

/// <summary>
/// Counts HWiNFO updates with a hitch within a time window (<see cref="PublishedProperties.StutterCount"/>). HWiNFO hands
/// over window statistics about every 2 s, never single frames, so this counts bad updates, not stuttered frames: two
/// hitches in one update count once. Not thread-safe: fed from the monitor's tick thread.
/// </summary>
public sealed class StutterCounter
{
    /// <summary>An update has a hitch when its slowest 0.1% of frames took at least this many times the average.</summary>
    public const double HitchFactor = 2;

    private readonly TimeSpan _window;
    private readonly Queue<TimeSpan> _hitches = new();

    public StutterCounter(TimeSpan window)
    {
        if (window <= TimeSpan.Zero) throw new ArgumentOutOfRangeException(nameof(window), window, "Must be positive.");
        _window = window;
    }

    /// <summary>Whether an update's framerates show a hitch: 0.1% low at most average / <see cref="HitchFactor"/>.</summary>
    /// <remarks>Frame time is 1000 / framerate, so "0.1% high frame time &gt;= 2x average" is "0.1% low FPS &lt;= FPS / 2".</remarks>
    public static bool IsHitch(double? fps, double? low01) => fps > 0 && low01 > 0 && low01 * HitchFactor <= fps;

    /// <summary>Records one HWiNFO update seen at <paramref name="now"/> and returns the hitches within the window.</summary>
    public int Add(TimeSpan now, bool hitch)
    {
        while (_hitches.Count > 0 && now - _hitches.Peek() >= _window) _hitches.Dequeue();
        if (hitch) _hitches.Enqueue(now);
        return _hitches.Count;
    }

    /// <summary>Forgets every hitch, e.g. when HWiNFO disconnects.</summary>
    public void Reset() => _hitches.Clear();
}
