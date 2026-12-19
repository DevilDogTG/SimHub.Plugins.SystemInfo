using System.Collections.Generic;
using System.Text.RegularExpressions;
using DevDogs.SystemInfo.Core.Hwinfo;

namespace DevDogs.SystemInfo.Core.Matching;

/// <summary>How several matching readings become one value.</summary>
public enum Aggregate
{
    /// <summary>The first matching reading.</summary>
    First,

    /// <summary>The highest of all readings matching the first candidate that matches anything.</summary>
    Max,

    /// <summary>The total of all readings matching the first candidate that matches anything.</summary>
    Sum,
}

/// <summary>One way to find a reading: in which sensors, of which type, with which original label.</summary>
public sealed record ReadingCandidate(SensorRole Role, ReadingType? Type, Regex Label)
{
    public ReadingCandidate(SensorRole role, ReadingType? type, string labelPattern)
        : this(role, type, new Regex(labelPattern, RegexOptions.CultureInvariant)) { }
}

/// <summary>A published property and its candidates, tried in order until one matches.</summary>
/// <param name="Slot">1-based: look only at that sensor among each candidate's role, e.g. the 2nd drive (ADR-0005).</param>
public sealed record PropertyRule(
    string Key, Quantity Quantity, Aggregate Aggregate, IReadOnlyList<ReadingCandidate> Candidates, int? Slot = null);
