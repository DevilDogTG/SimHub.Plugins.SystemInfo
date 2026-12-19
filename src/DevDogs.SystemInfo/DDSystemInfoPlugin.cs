using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Threading;
using System.Windows.Controls;
using System.Windows.Media;
using DevDogs.SystemInfo.Core;
using DevDogs.SystemInfo.Core.Dashboards;
using DevDogs.SystemInfo.Core.Hwinfo;
using DevDogs.SystemInfo.Core.Matching;
using DevDogs.SystemInfo.Core.Processes;
using DevDogs.SystemInfo.Core.Publishing;
using DevDogs.SystemInfo.Core.Updates;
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

    /// <summary>
    /// The plugin's updater, one per SimHub session (ADR-0004): the plugin instance a game switch creates must show the
    /// same state and cannot install twice.
    /// </summary>
    private static readonly Lazy<Updater?> SharedUpdater = new(CreateUpdater);

    /// <summary>The System Monitor dashboard's updater, one per SimHub session.</summary>
    private static readonly Lazy<DashboardUpdater?> SharedDashboardUpdater = new(CreateDashboardUpdater);

    /// <summary>1 once the page has checked for updates by itself in this SimHub session.</summary>
    private static int _autoChecked;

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
        RemoveUpdateLeftovers();
        _processes.ProbeFailed += (name, ex) =>
            SimHub.Logging.Current.Warn($"DevDogs System Info: checking process '{name}' failed", ex);
        AttachProcessProperties(_processes.Watch(Settings.WatchedProcesses));
        _processTimer = new Timer(_ => ProbeProcesses(), null, TimeSpan.Zero, ProcessInterval);
    }

    public Control GetWPFSettingsControl(PluginManager pluginManager) =>
        new SettingsControl(
            _processes,
            () => Settings.WatchedProcesses,
            ApplyWatchedProcesses,
            GetType().Name + ".",
            Version,
            Settings,
            () => this.SaveCommonSettings(SettingsKey, Settings),
            SharedUpdater.Value,
            SharedDashboardUpdater.Value,
            RestartSimHub,
            () => Interlocked.Exchange(ref _autoChecked, 1) == 0);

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

    /// <summary>The folder SimHub loaded this plugin from (its install folder): updates replace the files there.</summary>
    private static string PluginFolder => Path.GetDirectoryName(typeof(DDSystemInfoPlugin).Assembly.Location) ?? "";

    private static Updater? CreateUpdater()
    {
        if (!SemanticVersion.TryParse(Version, out var installed) || PluginFolder.Length == 0)
        {
            SimHub.Logging.Current.Warn($"DevDogs System Info: version '{Version}' or folder '{PluginFolder}' unusable; update checks are off");
            return null;
        }

        var updater = Updater.ForGitHub(installed!, PluginFolder);
        updater.StatusChanged += (_, _) => Log("update", updater.Status.Stage, updater.Status.Channel, updater.Status.Release, updater.Status.Error);
        return updater;
    }

    private static DashboardUpdater? CreateDashboardUpdater()
    {
        if (!SemanticVersion.TryParse(Version, out var installed) || PluginFolder.Length == 0)
        {
            return null;
        }

        var updater = DashboardUpdater.ForGitHub(DashboardProduct.SystemMonitor, PluginFolder, installed!);
        updater.StatusChanged += (_, _) =>
        {
            var s = updater.Status;
            Log(updater.Product.Name + " dashboard", s.Stage, s.Channel, s.Release,
                s.Error ?? s.Result?.FontsError,
                (s.Result?.Backup is { } backup ? $", previous copy in {backup}" : "")
                + (s.Result?.FontsAdded is { Count: > 0 } fonts ? $", fonts added: {string.Join(", ", fonts)}" : ""));
        };
        return updater;
    }

    /// <summary>Logs a check's or an install's outcome; checks and installs in progress are not logged.</summary>
    private static void Log(string what, UpdateStage stage, UpdateChannel channel, ReleaseInfo? release, string? error, string extra = "")
    {
        if (stage is UpdateStage.Idle or UpdateStage.Checking or UpdateStage.Installing) return;
        var message = $"DevDogs System Info: {what} ({channel}): {stage}"
            + (release is not null ? $" {release.Version}" : "") + extra + (error is not null ? $": {error}" : "");
        if (stage is UpdateStage.CheckFailed or UpdateStage.InstallFailed) SimHub.Logging.Current.Warn(message);
        else SimHub.Logging.Current.Info(message);
    }

    /// <summary>Deletes what the last update replaced (no longer loaded after the restart) and interrupted dashboard installs.</summary>
    private static void RemoveUpdateLeftovers()
    {
        if (PluginFolder.Length == 0) return;
        try
        {
            var files = PluginFileSwap.RemoveLeftovers(PluginFolder);
            if (files > 0)
                SimHub.Logging.Current.Info($"DevDogs System Info: removed {files} files the last update replaced");
            var folders = DashboardInstall.RemoveLeftovers(
                Path.Combine(PluginFolder, DashboardInstall.TemplatesFolderName), DashboardProduct.SystemMonitor);
            if (folders > 0)
                SimHub.Logging.Current.Info($"DevDogs System Info: removed {folders} folders an interrupted dashboard install left");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
        {
            SimHub.Logging.Current.Warn($"DevDogs System Info: could not look for files the last update replaced: {ex.Message}");
        }
    }

    /// <summary>Asks SimHub to exit and start again; <see langword="false"/> when this SimHub cannot do that for a plugin.</summary>
    private bool RestartSimHub()
    {
        try
        {
            RequestRestart(PluginManager);
            return true;
        }
        catch (MissingMethodException)
        {
            return false;
        }
    }

    /// <summary>
    /// Calls <c>PluginManager.RequestApplicationExit(true)</c>. In its own method so a SimHub without it fails with
    /// <see cref="MissingMethodException"/> when this method is compiled, which <see cref="RestartSimHub"/> catches.
    /// </summary>
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void RequestRestart(PluginManager pluginManager) => pluginManager.RequestApplicationExit(true);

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
