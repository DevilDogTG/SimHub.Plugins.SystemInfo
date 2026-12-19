using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using DevDogs.SystemInfo.Core.Hwinfo;

namespace DevDogs.SystemInfo.Core.Matching;

/// <summary>Which hardware a rule looks at. Resolved per snapshot to concrete sensors.</summary>
public enum SensorRole
{
    /// <summary>Main CPU sensor, <c>CPU [#0]: Intel Core i5-14600K</c> (clocks, usage).</summary>
    Cpu,

    /// <summary><c>CPU [#0]: ...: Enhanced</c> (package temperature and power).</summary>
    CpuEnhanced,

    /// <summary>Every sensor of the primary CPU (<c>CPU [#0]: ...</c>, any suffix), Enhanced first.</summary>
    CpuAny,

    /// <summary>Primary graphics card: first <c>dGPU [#N]</c>, else first <c>GPU [#N]</c>, else <c>iGPU [#N]</c>.</summary>
    Gpu,

    /// <summary><c>System: ...</c> (physical and virtual memory).</summary>
    System,

    /// <summary><c>Memory Timings</c> (memory clock).</summary>
    MemoryTimings,

    /// <summary>RivaTuner Statistics Server framerate.</summary>
    Rtss,

    /// <summary>HWiNFO's PresentMon framerate (foreground app).</summary>
    PresentMon,

    /// <summary>
    /// Physical drives, <c>Drive: EDILOCA EN705 1TB (serial) [C:]</c>, in slot order (ADR-0005): by first drive letter,
    /// drives without one last, then by instance. Virtual disks are left out.
    /// </summary>
    Drive,

    /// <summary>Network adapters, <c>Network: Intel Wi-Fi 6E AX211 160MHz</c>.</summary>
    Network,

    /// <summary>Anything that isn't one of the above: motherboard Super I/O, S.M.A.R.T., WHEA.</summary>
    Board,
}

/// <summary>A physical drive as HWiNFO names it: model without serial, and its drive letters (e.g. <c>C:</c>, or empty).</summary>
public sealed record DriveDescription(string Model, string Letters);

/// <summary>Picks the sensors behind each <see cref="SensorRole"/> from their original names (ADR-0003).</summary>
public sealed class SensorClassifier
{
    private static readonly Regex CpuName = new(@"^CPU \[#(?<n>\d+)\]: (?<model>[^:]+)(?<suffix>: .+)?$");
    private static readonly Regex GpuName = new(@"^(?<kind>dGPU|GPU|iGPU) \[#(?<n>\d+)\]: (?<model>[^:]+)(: .+)?$");

    // Drive: <model> (<serial>) [<letters>]; serial and letters are optional (Msft Virtual Disk has neither).
    private static readonly Regex DriveName = new(@"^Drive: (?<model>.+?)(?: \((?<serial>[^()]*)\))?(?: \[(?<letters>[^\]]*)\])?$");
    private static readonly Regex DriveLetter = new(@"[A-Za-z]:");

    private readonly Dictionary<SensorRole, IReadOnlyList<HwinfoSensor>> _roles = new();

    public SensorClassifier(IReadOnlyList<HwinfoSensor> sensors)
    {
        var cpus = sensors
            .Select(s => (Sensor: s, Match: CpuName.Match(s.Name)))
            .Where(x => x.Match.Success)
            .ToList();
        var primaryCpu = cpus.Select(x => x.Match.Groups["n"].Value).OrderBy(int.Parse).FirstOrDefault();
        var cpuFamily = cpus.Where(x => x.Match.Groups["n"].Value == primaryCpu).ToList();

        var main = cpuFamily.FirstOrDefault(x => !x.Match.Groups["suffix"].Success);
        CpuModel = main.Match?.Groups["model"].Value.Trim();
        var enhanced = cpuFamily.Where(x => x.Match.Groups["suffix"].Value == ": Enhanced").Select(x => x.Sensor).ToList();

        _roles[SensorRole.Cpu] = main.Sensor is null ? [] : [main.Sensor];
        _roles[SensorRole.CpuEnhanced] = enhanced;
        _roles[SensorRole.CpuAny] = enhanced.Concat(cpuFamily.Select(x => x.Sensor).Except(enhanced)).ToList();

        var gpus = sensors
            .Select(s => (Sensor: s, Match: GpuName.Match(s.Name)))
            .Where(x => x.Match.Success)
            .ToList();
        var gpu = gpus.FirstOrDefault(x => x.Match.Groups["kind"].Value == "dGPU");
        if (gpu.Sensor is null) gpu = gpus.FirstOrDefault(x => x.Match.Groups["kind"].Value == "GPU");
        if (gpu.Sensor is null) gpu = gpus.FirstOrDefault();
        GpuModel = gpu.Match?.Groups["model"].Value.Trim();
        _roles[SensorRole.Gpu] = gpu.Sensor is null ? [] : [gpu.Sensor];

        _roles[SensorRole.System] = sensors.Where(s => s.Name.StartsWith("System: ")).ToList();
        _roles[SensorRole.MemoryTimings] = sensors.Where(s => s.Name == "Memory Timings").ToList();
        _roles[SensorRole.Rtss] = sensors.Where(s => s.Name == "RTSS").ToList();
        _roles[SensorRole.PresentMon] = sensors.Where(s => s.Name.StartsWith("PresentMon")).ToList();

        // A virtual disk's I/O also lands on the physical drive that holds it: counting both would double it.
        var drives = sensors
            .Select(s => (Sensor: s, Match: DriveName.Match(s.Name)))
            .Where(x => x.Match.Success)
            .ToList();
        var physical = drives
            .Where(x => x.Match.Groups["model"].Value.IndexOf("Virtual Disk", StringComparison.OrdinalIgnoreCase) < 0)
            .Select(x => (x.Sensor, Drive: new DriveDescription(
                x.Match.Groups["model"].Value.Trim(),
                string.Join(" ", DriveLetter.Matches(x.Match.Groups["letters"].Value).Cast<Match>().Select(m => m.Value.ToUpperInvariant())))))
            .OrderBy(x => x.Drive.Letters.Length == 0)
            .ThenBy(x => x.Drive.Letters, StringComparer.Ordinal)
            .ThenBy(x => x.Sensor.Instance)
            .ThenBy(x => x.Sensor.Index)
            .ToList();
        _roles[SensorRole.Drive] = physical.Select(x => x.Sensor).ToList();
        Drives = physical.Select(x => x.Drive).ToList();
        _roles[SensorRole.Network] = sensors.Where(s => s.Name.StartsWith("Network: ")).ToList();

        var classified = new HashSet<HwinfoSensor>(_roles.Values.SelectMany(x => x)
            .Concat(cpus.Select(x => x.Sensor)).Concat(gpus.Select(x => x.Sensor)).Concat(drives.Select(x => x.Sensor)));
        _roles[SensorRole.Board] = sensors.Where(s => !classified.Contains(s)).ToList();
    }

    /// <summary>Physical drives in slot order, matching <see cref="SensorRole.Drive"/>.</summary>
    public IReadOnlyList<DriveDescription> Drives { get; }

    /// <summary>e.g. <c>Intel Core i5-14600K</c>; <c>null</c> when HWiNFO reports no CPU sensor.</summary>
    public string? CpuModel { get; }

    /// <summary>e.g. <c>AMD Radeon RX 9070 XT</c> (board name dropped); <c>null</c> without a GPU sensor.</summary>
    public string? GpuModel { get; }

    public IReadOnlyList<HwinfoSensor> Sensors(SensorRole role) => _roles[role];
}
