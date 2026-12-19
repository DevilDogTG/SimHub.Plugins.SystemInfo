using System;
using System.Collections.Generic;
using DevDogs.SystemInfo.Core.Hardware;
using DevDogs.SystemInfo.Core.Hwinfo;
using DevDogs.SystemInfo.Core.Matching;

namespace DevDogs.SystemInfo.Core.Publishing;

/// <summary>
/// Turns HWiNFO's shared memory into the published property values. <see cref="Tick"/> runs on one background thread;
/// <see cref="Values"/> can be read from any thread (it is replaced, never mutated).
/// </summary>
public sealed class SystemInfoMonitor : IDisposable
{
    private static readonly IReadOnlyDictionary<string, double?> NoValues = new Dictionary<string, double?>();

    /// <summary>How long a network peak holds <see cref="PublishedProperties.NetworkScale"/> up (ADR-0005).</summary>
    public static readonly TimeSpan NetworkScaleWindow = TimeSpan.FromSeconds(60);

    private readonly HwinfoConnection _connection;
    private readonly Func<TimeSpan> _now;
    /// <summary>How long a hitch counts towards <see cref="PublishedProperties.StutterCount"/>.</summary>
    public static readonly TimeSpan StutterWindow = TimeSpan.FromSeconds(60);

    private readonly PeakScale _networkScale = new(NetworkScaleWindow, minimum: 1);
    private readonly StutterCounter _stutter = new(StutterWindow);
    private long? _stutterPollTime;
    private int _stutterCount;
    private readonly IReadOnlyList<PropertyRule> _rules;
    private readonly Func<IReadOnlyDictionary<string, ReadingSelector>> _overrides;
    private LiveReader? _reader;
    private long? _lastPollTime;
    private bool _connected;
    private volatile bool _invalidated;
    private volatile Resolution? _resolution;
    private volatile Dictionary<string, object?> _values;
    private volatile StaticHardware _hardware = StaticHardware.None;

    public SystemInfoMonitor(
        ISharedMemoryOpener opener,
        Func<IReadOnlyDictionary<string, ReadingSelector>> overrides,
        IReadOnlyList<PropertyRule>? rules = null)
        : this(new HwinfoConnection(opener), overrides, rules) { }

    internal SystemInfoMonitor(
        HwinfoConnection connection,
        Func<IReadOnlyDictionary<string, ReadingSelector>> overrides,
        IReadOnlyList<PropertyRule>? rules = null,
        Func<TimeSpan>? now = null)
    {
        _connection = connection;
        _now = now ?? HwinfoConnection.StopwatchClock();
        _overrides = overrides;
        _rules = rules ?? BuiltInRules.All;
        _values = PublishedProperties.Compute(null, NoValues, _hardware);
    }

    /// <summary>Latest value per <see cref="PublishedProperties.Keys"/> entry.</summary>
    public IReadOnlyDictionary<string, object?> Values => _values;

    /// <summary>Current bindings (for the settings page); <c>null</c> while disconnected.</summary>
    public Resolution? Resolution => _resolution;

    public HwinfoHeader? Header => _connection.Header;

    /// <summary>Static facts from Windows; can be set after start because probing them is slow.</summary>
    public StaticHardware Hardware
    {
        get => _hardware;
        set
        {
            _hardware = value;
            _lastPollTime = null; // recompute derived values on the next tick
        }
    }

    /// <summary>Raised on the tick thread when HWiNFO connects or disconnects.</summary>
    public event Action<bool>? ConnectionChanged;

    /// <summary>Re-resolve on the next tick, e.g. after the user changed an override.</summary>
    public void Invalidate() => _invalidated = true;

    public void Tick()
    {
        if (!_connection.Poll() || _connection.Memory is not { } memory)
        {
            Disconnect();
            return;
        }

        var header = _connection.Header!.Value;
        if (_reader is null || _invalidated || !_reader.Fits(header))
        {
            if (!Resolve(memory, header)) return;
        }
        // HWiNFO stamps each update; between updates the values can't have changed.
        else if (header.PollTime == _lastPollTime)
        {
            return;
        }

        var values = _reader!.Read(memory);
        if (values is null)
        {
            // Readings moved (HWiNFO restarted or added a sensor with the same counts): bind again once.
            if (!Resolve(memory, header) || (values = _reader!.Read(memory)) is null) return;
        }
        values = FramerateSource.PreferLiveLows(_resolution!, values);

        _lastPollTime = header.PollTime;
        _values = PublishedProperties.Compute(
            _resolution, values, _hardware, NetworkScale(values), StutterCount(values, header.PollTime));
        if (_connected) return;
        _connected = true;
        ConnectionChanged?.Invoke(true);
    }

    private bool Resolve(ISharedMemory memory, HwinfoHeader header)
    {
        _invalidated = false;
        var snapshot = HwinfoSnapshot.Read(memory, header);
        if (snapshot is null) return false; // HWiNFO grew the block mid-read; next tick reopens or retries

        _resolution = SensorResolver.Resolve(snapshot, _rules, _overrides());
        _reader = new LiveReader(_resolution, header);
        return true;
    }

    /// <summary>Feeds the larger of download and upload into the rolling peak; <c>null</c> without network sensors.</summary>
    private double? NetworkScale(IReadOnlyDictionary<string, double?> values)
    {
        values.TryGetValue(PublishedProperties.NetworkDownload, out var down);
        values.TryGetValue(PublishedProperties.NetworkUpload, out var up);
        if (down is null && up is null)
        {
            _networkScale.Reset();
            return null;
        }
        return _networkScale.Add(_now(), Math.Max(down ?? 0, up ?? 0));
    }

    /// <summary>
    /// Feeds each HWiNFO update into the stutter count once (a recompute for new hardware facts reuses the poll time);
    /// <c>null</c> without RTSS or PresentMon.
    /// </summary>
    private int? StutterCount(IReadOnlyDictionary<string, double?> values, long pollTime)
    {
        values.TryGetValue(PublishedProperties.FpsCurrent, out var fps);
        values.TryGetValue(PublishedProperties.FpsLow01, out var low01);
        if (fps is null && low01 is null)
        {
            ResetStutter();
            return null;
        }
        if (pollTime != _stutterPollTime)
        {
            _stutterPollTime = pollTime;
            _stutterCount = _stutter.Add(_now(), StutterCounter.IsHitch(fps, low01));
        }
        return _stutterCount;
    }

    private void ResetStutter()
    {
        _stutter.Reset();
        _stutterPollTime = null;
        _stutterCount = 0;
    }

    private void Disconnect()
    {
        _networkScale.Reset();
        ResetStutter();
        _reader = null;
        _resolution = null;
        _lastPollTime = null;
        if (!_connected) return;
        _connected = false;
        _values = PublishedProperties.Compute(null, NoValues, _hardware);
        ConnectionChanged?.Invoke(false);
    }

    public void Dispose() => _connection.Dispose();
}
