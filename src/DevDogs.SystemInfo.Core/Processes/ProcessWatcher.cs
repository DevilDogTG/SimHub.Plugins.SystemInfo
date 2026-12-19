using System;
using System.Collections.Generic;
using System.Linq;

namespace DevDogs.SystemInfo.Core.Processes;

/// <summary>
/// Whether each watched process is running, keyed by <see cref="ProcessNames.RunningKey"/>. <see cref="Tick"/> runs on
/// one background timer (a couple of seconds apart, never per frame); <see cref="Values"/> can be read from any thread
/// (it is replaced, never mutated).
/// </summary>
public sealed class ProcessWatcher
{
    private readonly IProcessProbe _probe;
    private readonly object _gate = new();
    private IReadOnlyList<string> _names = [];
    private volatile Dictionary<string, bool> _values = new(StringComparer.OrdinalIgnoreCase);

    public ProcessWatcher(IProcessProbe probe) => _probe = probe;

    /// <summary>Raised from <see cref="Tick"/> when a probe fails; the process then counts as not running.</summary>
    public event Action<string, Exception>? ProbeFailed;

    /// <summary>Names currently watched, as <see cref="ProcessNames.Parse"/> returned them.</summary>
    public IReadOnlyList<string> Names => _names;

    /// <summary>
    /// Latest state per key, matched case-insensitively like Windows process names (a key keeps the spelling it was first
    /// published with). Keys of names no longer watched stay, as <c>false</c>, because SimHub cannot remove a property.
    /// </summary>
    public IReadOnlyDictionary<string, bool> Values => _values;

    /// <summary>Running state of a key; <c>false</c> for keys never watched or not probed yet.</summary>
    public bool IsRunning(string key) => _values.TryGetValue(key, out var running) && running;

    /// <summary>Replaces the watched list.</summary>
    /// <returns>Keys that are new to <see cref="Values"/>, so the caller can publish them.</returns>
    public IReadOnlyList<string> Watch(string? list)
    {
        lock (_gate)
        {
            _names = ProcessNames.Parse(list);
            var values = new Dictionary<string, bool>(_values, StringComparer.OrdinalIgnoreCase);
            var added = new List<string>();
            foreach (var key in _names.Select(ProcessNames.RunningKey))
                if (!values.ContainsKey(key))
                {
                    values[key] = false;
                    added.Add(key);
                }
            _values = values;
            return added;
        }
    }

    /// <summary>Probes every watched name once.</summary>
    public void Tick()
    {
        var names = _names;
        var running = new Dictionary<string, bool>(StringComparer.OrdinalIgnoreCase);
        foreach (var name in names)
        {
            bool isRunning;
            try { isRunning = _probe.IsRunning(name); }
            catch (Exception ex)
            {
                isRunning = false;
                ProbeFailed?.Invoke(name, ex);
            }
            running[ProcessNames.RunningKey(name)] = isRunning;
        }

        lock (_gate)
        {
            var values = new Dictionary<string, bool>(_values, StringComparer.OrdinalIgnoreCase);
            foreach (var key in values.Keys.ToList())
                values[key] = running.TryGetValue(key, out var r) && r; // unwatched keys fall back to false
            _values = values;
        }
    }
}
