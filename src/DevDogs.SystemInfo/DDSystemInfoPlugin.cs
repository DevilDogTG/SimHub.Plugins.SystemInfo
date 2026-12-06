using System;
using System.Collections.Generic;
using System.Reflection;
using System.Threading;
using System.Windows.Controls;
using System.Windows.Media;
using DevDogs.SystemInfo.Hwinfo;
using DevDogs.SystemInfo.Matching;
using DevDogs.SystemInfo.Processes;
using DevDogs.SystemInfo.Publishing;
using DevDogs.SystemInfo.UI;
using SimHub.Plugins;

namespace DevDogs.SystemInfo;

/// <summary>
/// Publishes HWiNFO64 sensors as hardware-agnostic SimHub properties (<c>DDSystemInfoPlugin.*</c>, ADR-0002).
/// </summary>
[PluginName("DevDogs System Info")]
[PluginAuthor("DevilDogTG")]
[PluginDescription("HWiNFO64 sensors as hardware-agnostic properties: CPU, GPU, RAM and FPS; and whether chosen programs are running.")]
public sealed class DDSystemInfoPlugin : IPlugin, IWPFSettingsV2
{
    /// <summary>The key SimHub stores <see cref="PluginSettings"/> under.</summary>
    private const string SettingsKey = "Settings";

    /// <summary>Process checks enumerate every process on the PC: every 2 s is plenty for "is OBS open" and keeps it off SimHub's frame loop.</summary>
    private static readonly TimeSpan ProcessInterval = TimeSpan.FromSeconds(2);

    /// <summary>HWiNFO polls every 2 s by default; 250 ms keeps up with faster polling without touching shared memory at 60 Hz.</summary>
    private static readonly TimeSpan ReadInterval = TimeSpan.FromMilliseconds(250);

    private static readonly IReadOnlyDictionary<string, ReadingSelector> NoOverrides = new Dictionary<string, ReadingSelector>();

    private readonly ProcessWatcher _processes = new(new SystemProcessProbe());
    private SystemInfoMonitor? _monitor;
    private Timer? _timer;
    private Timer? _processTimer;
    private bool _hardwareProbed;
    private int _polling;
    private int _probing;

    public PluginManager PluginManager { get; set; } = null!;

    /// <summary>Name in SimHub's left menu; the full plugin name stays on the plugin list.</summary>
    public string LeftMenuTitle => "System Info";

    public ImageSource PictureIcon { get; } = PluginIcon.Create();

    /// <summary>User settings; loaded in <see cref="Init"/>.</summary>
    public PluginSettings Settings { get; private set; } = new();

    public void Init(PluginManager pluginManager)
    {
        var monitor = new SystemInfoMonitor(new MemoryMappedHwinfoOpener(), () => NoOverrides);
        monitor.ConnectionChanged += OnConnectionChanged;
        _monitor = monitor;

        foreach (var key in PublishedProperties.Keys)
            this.AttachDelegate(key, () => monitor.Values[key]);

        // Reads run off SimHub's data loop so a slow or missing HWiNFO never stalls it.
        _timer = new Timer(_ => Poll(), null, TimeSpan.Zero, ReadInterval);

        Settings = this.ReadCommonSettings(SettingsKey, () => new PluginSettings());
        _processes.ProbeFailed += (name, ex) =>
            SimHub.Logging.Current.Warn($"DevDogs System Info: checking process '{name}' failed", ex);
        AttachProcessProperties(_processes.Watch(Settings.WatchedProcesses));
        _processTimer = new Timer(_ => ProbeProcesses(), null, TimeSpan.Zero, ProcessInterval);
    }

    public Control GetWPFSettingsControl(PluginManager pluginManager) =>
        new SettingsControl(_processes, () => Settings.WatchedProcesses, ApplyWatchedProcesses, GetType().Name + ".", Version);

    /// <summary>Saves a new watched-process list and publishes properties for names not seen before.</summary>
    private void ApplyWatchedProcesses(string list)
    {
        Settings.WatchedProcesses = list;
        AttachProcessProperties(_processes.Watch(list));
        this.SaveCommonSettings(SettingsKey, Settings);
        ThreadPool.QueueUserWorkItem(_ => ProbeProcesses()); // show the new names' state without waiting 2 s
    }

    private void AttachProcessProperties(IEnumerable<string> keys)
    {
        foreach (var key in keys)
            this.AttachDelegate(key, () => _processes.IsRunning(key));
    }

    private void ProbeProcesses()
    {
        if (Interlocked.Exchange(ref _probing, 1) == 1) return;
        try { _processes.Tick(); }
        catch (Exception ex) { SimHub.Logging.Current.Error("DevDogs System Info: checking processes failed", ex); }
        finally { Volatile.Write(ref _probing, 0); }
    }

    /// <summary>Version including any pre-release suffix, for example <c>0.2.0-dev.1</c>.</summary>
    private static string Version =>
        typeof(DDSystemInfoPlugin).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion.Split('+')[0]
        ?? "unknown";

    public void End(PluginManager pluginManager)
    {
        using var stopped = new ManualResetEvent(false);
        if (_timer?.Dispose(stopped) == true)
            stopped.WaitOne(TimeSpan.FromSeconds(2));
        _timer = null;
        using var processesStopped = new ManualResetEvent(false);
        if (_processTimer?.Dispose(processesStopped) == true)
            processesStopped.WaitOne(TimeSpan.FromSeconds(2));
        _processTimer = null;
        this.SaveCommonSettings(SettingsKey, Settings);
        _monitor?.Dispose();
        _monitor = null;
    }

    private void Poll()
    {
        // Timer callbacks can overlap if a read stalls; skip instead of queueing up.
        if (Interlocked.Exchange(ref _polling, 1) == 1) return;
        try
        {
            var monitor = _monitor;
            if (monitor is null) return;

            if (!_hardwareProbed)
            {
                // WMI takes a moment; doing it here keeps SimHub's startup fast.
                _hardwareProbed = true;
                monitor.Hardware = StaticHardwareProbe.Probe();
            }

            monitor.Tick();
        }
        catch (Exception ex)
        {
            SimHub.Logging.Current.Error("DevDogs System Info: reading HWiNFO failed", ex);
        }
        finally
        {
            Volatile.Write(ref _polling, 0);
        }
    }

    private void OnConnectionChanged(bool connected)
    {
        var monitor = _monitor;
        if (!connected || monitor?.Header is not { } h || monitor.Resolution is not { } resolution)
        {
            SimHub.Logging.Current.Info("DevDogs System Info: HWiNFO shared memory not available, retrying");
            return;
        }

        var unresolved = new List<string>();
        foreach (var property in resolution.Properties.Values)
            if (!property.IsResolved) unresolved.Add(property.Rule.Key);

        SimHub.Logging.Current.Info(
            $"DevDogs System Info: HWiNFO shared memory v{h.Version}.{h.Revision} connected " +
            $"({h.SensorCount} sensors, {h.ReadingCount} readings, polling {h.PollingPeriodMs?.ToString() ?? "?"} ms); " +
            $"CPU '{resolution.CpuModel}', GPU '{resolution.GpuModel}', " +
            (unresolved.Count == 0 ? "all properties bound" : $"not found: {string.Join(", ", unresolved)}"));
    }
}
