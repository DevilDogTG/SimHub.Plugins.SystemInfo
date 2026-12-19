using System.Collections.Generic;
using DevDogs.SystemInfo.Core.Matching;

namespace DevDogs.SystemInfo.Core.Publishing;

/// <summary>
/// Keeps <c>FPS.Current</c>, <c>FPS.Low1</c> and <c>FPS.Low01</c> on one tool that computes its lows (ADR-0008). The FPS
/// rules bind RTSS first, by presence; RTSS can render while leaving its 1% and 0.1% lows at 0, which made every
/// pacing value, frame time and the stutter count read nothing. Then all three come from PresentMon, never a mix:
/// the two tools can watch different apps.
/// </summary>
public static class FramerateSource
{
    public const string PresentMonCurrent = "PresentMon.FPS.Current";
    public const string PresentMonLow1 = "PresentMon.FPS.Low1";
    public const string PresentMonLow01 = "PresentMon.FPS.Low01";

    /// <summary>Rule-backed values used only here; not published.</summary>
    public static IReadOnlyList<string> InternalKeys { get; } = [PresentMonCurrent, PresentMonLow1, PresentMonLow01];

    private static readonly (string Published, string PresentMon)[] Family =
    [
        (PublishedProperties.FpsCurrent, PresentMonCurrent),
        (PublishedProperties.FpsLow1, PresentMonLow1),
        (PublishedProperties.FpsLow01, PresentMonLow01),
    ];

    /// <summary>
    /// <paramref name="values"/> with the FPS family taken from PresentMon when the bound source renders (FPS above 0)
    /// with no 1% low and PresentMon's framerate and 1% low are live; otherwise <paramref name="values"/> unchanged.
    /// A user override on any of the three keeps them as bound.
    /// </summary>
    public static IReadOnlyDictionary<string, double?> PreferLiveLows(
        Resolution resolution, IReadOnlyDictionary<string, double?> values)
    {
        foreach (var (published, _) in Family)
            if (resolution.Properties.TryGetValue(published, out var p) && p.Source == ResolutionSource.Override)
                return values;

        if (!(Get(values, PublishedProperties.FpsCurrent) > 0) || Get(values, PublishedProperties.FpsLow1) > 0)
            return values;
        if (!(Get(values, PresentMonCurrent) > 0) || !(Get(values, PresentMonLow1) > 0))
            return values;

        var switched = new Dictionary<string, double?>(values.Count);
        foreach (var pair in values) switched[pair.Key] = pair.Value;
        foreach (var (published, presentMon) in Family) switched[published] = Get(values, presentMon);
        return switched;
    }

    private static double? Get(IReadOnlyDictionary<string, double?> values, string key) =>
        values.TryGetValue(key, out var v) ? v : null;
}
