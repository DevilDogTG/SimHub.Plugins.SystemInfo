using System.Collections.Generic;
using System.Linq;
using DevDogs.SystemInfo.Core.Hwinfo;
using static DevDogs.SystemInfo.Core.Matching.SensorRole;

namespace DevDogs.SystemInfo.Core.Matching;

/// <summary>
/// Default rules for Intel / AMD CPUs and AMD / NVIDIA GPUs. Candidates marked "seen" exist in a recorded fixture;
/// the others follow HWiNFO's naming for that vendor and still need a fixture from real hardware.
/// </summary>
public static class BuiltInRules
{
    /// <summary>How many drives get their own <c>Disk.&lt;n&gt;.*</c> properties (ADR-0005).</summary>
    public const int DriveSlots = 4;

    public static IReadOnlyList<PropertyRule> All { get; } =
    [
        Rule("CPU.Temperature", Quantity.Temperature,
            C(CpuEnhanced, ReadingType.Temperature, @"^CPU Package$"),          // Intel, seen
            C(CpuEnhanced, ReadingType.Temperature, @"^CPU \(Tctl/Tdie\)$"),    // AMD
            C(CpuAny, ReadingType.Temperature, @"^CPU Package$"),
            C(CpuAny, ReadingType.Temperature, @"^CPU Die \(average\)$")),
        Rule("CPU.Load", Quantity.Percent,
            C(Cpu, ReadingType.Usage, @"^Total CPU Usage$")),                   // seen
        Rule("CPU.Clock", Quantity.Clock, Aggregate.Max,
            // P-core 0 Clock / E-core 6 Clock (Intel hybrid, seen), Core 0 Clock (older Intel), Core 0 Clock (perf #1/1) (AMD)
            C(Cpu, ReadingType.Clock, @"^(P-core|E-core|Core) \d+ Clock\b")),
        Rule("CPU.Power", Quantity.Power,
            C(CpuEnhanced, ReadingType.Power, @"^CPU Package Power$"),          // Intel seen, AMD same label
            C(CpuAny, ReadingType.Power, @"^CPU Package Power$")),
        Rule("CPU.FanSpeed", Quantity.FanSpeed,
            // Motherboard headers: CPU (MSI Nuvoton, seen), CPU Fan, CPU_FAN, CPU1 ... Overrides cover the rest.
            C(Board, ReadingType.Fan, @"(?i)^CPU([ _]?FAN)?\s*\d?$")),

        Rule("GPU.Temperature", Quantity.Temperature,
            C(Gpu, ReadingType.Temperature, @"^GPU Temperature$")),             // seen
        Rule("GPU.HotSpot", Quantity.Temperature,
            C(Gpu, ReadingType.Temperature, @"^GPU Hot ?Spot Temperature$")),   // seen
        Rule("GPU.MemoryTemperature", Quantity.Temperature,
            C(Gpu, ReadingType.Temperature, @"^GPU Memory Junction Temperature$"), // seen
            C(Gpu, ReadingType.Temperature, @"^GPU Memory Temperature$")),
        Rule("GPU.Load", Quantity.Percent,
            C(Gpu, ReadingType.Usage, @"^GPU Utilization$"),                    // AMD, seen
            C(Gpu, ReadingType.Usage, @"^GPU Core Load$"),                      // NVIDIA
            C(Gpu, ReadingType.Usage, @"^GPU D3D Usage$")),
        Rule("GPU.Power", Quantity.Power,
            C(Gpu, ReadingType.Power, @"^Total Board Power \(TBP\)$"),          // AMD, seen
            C(Gpu, ReadingType.Power, @"^GPU Power$"),                          // NVIDIA
            C(Gpu, ReadingType.Power, @"^Total Graphics Power \(TGP\)$"),       // AMD, seen
            C(Gpu, ReadingType.Power, @"^GPU ASIC Power$")),
        Rule("GPU.FanSpeed", Quantity.FanSpeed,
            C(Gpu, ReadingType.Fan, @"^GPU Fan\d?$")),                          // GPU Fan (AMD, seen), GPU Fan1 (NVIDIA)
        Rule("GPU.Clock", Quantity.Clock,
            C(Gpu, ReadingType.Clock, @"^GPU Clock$")),                         // seen
        Rule("GPU.MemoryClock", Quantity.Clock,
            C(Gpu, ReadingType.Clock, @"^GPU Memory Clock$")),                  // seen
        Rule("GPU.VRAM.Used", Quantity.Memory,
            C(Gpu, null, @"^GPU D3D Memory Dedicated$"),                        // from Windows, any vendor, seen
            C(Gpu, null, @"^GPU Memory Allocated$"),
            C(Gpu, null, @"^GPU Memory Usage$")),
        Rule("GPU.VRAM.Dynamic", Quantity.Memory,
            C(Gpu, null, @"^GPU D3D Memory Dynamic$")),                         // seen

        Rule("RAM.Used", Quantity.Memory,
            C(SensorRole.System, null, @"^Physical Memory Used$")),             // seen
        Rule("RAM.Free", Quantity.Memory,
            C(SensorRole.System, null, @"^Physical Memory Available$")),        // seen
        Rule("RAM.Load", Quantity.Percent,
            C(SensorRole.System, null, @"^Physical Memory Load$")),             // seen
        Rule("RAM.Clock", Quantity.Clock,
            C(MemoryTimings, ReadingType.Clock, @"^Memory Clock$")),            // seen; x2 for MT/s

        Rule("FPS.Current", Quantity.Framerate,
            C(Rtss, null, @"^Framerate$"),                                      // seen
            C(PresentMon, null, @"^Framerate Presented \(avg\)$")),             // seen
        Rule("FPS.Low1", Quantity.Framerate,
            C(Rtss, null, @"^Framerate 1% Low$"),                               // seen
            C(PresentMon, null, @"^Framerate Presented \(1% low\)$")),          // seen
        Rule("FPS.Low01", Quantity.Framerate,
            C(Rtss, null, @"^Framerate 0\.1% Low$"),                            // seen
            C(PresentMon, null, @"^Framerate Presented \(0\.1% low\)$")),       // seen
        // PresentMon alone, for when RTSS renders but leaves its lows at 0 (FramerateSource, ADR-0008); not published.
        Rule("PresentMon.FPS.Current", Quantity.Framerate,
            C(PresentMon, null, @"^Framerate Presented \(avg\)$")),
        Rule("PresentMon.FPS.Low1", Quantity.Framerate,
            C(PresentMon, null, @"^Framerate Presented \(1% low\)$")),
        Rule("PresentMon.FPS.Low01", Quantity.Framerate,
            C(PresentMon, null, @"^Framerate Presented \(0\.1% low\)$")),

        // Every physical drive and every adapter, added up (ADR-0005).
        Rule("Disk.ReadRate", Quantity.Throughput, Aggregate.Sum,
            C(Drive, null, @"^Read Rate$")),                                    // seen
        Rule("Disk.WriteRate", Quantity.Throughput, Aggregate.Sum,
            C(Drive, null, @"^Write Rate$")),                                   // seen
        Rule("Network.Download", Quantity.Bitrate, Aggregate.Sum,
            C(Network, null, @"^Current DL rate$")),                            // seen
        Rule("Network.Upload", Quantity.Bitrate, Aggregate.Sum,
            C(Network, null, @"^Current UP rate$")),                            // seen

        .. Enumerable.Range(1, DriveSlots).SelectMany(DriveSlot),
    ];

    /// <summary>One drive's own values, <c>Disk.&lt;n&gt;.*</c>; drives are numbered in letter order (ADR-0005).</summary>
    private static IEnumerable<PropertyRule> DriveSlot(int n) =>
    [
        new($"Disk.{n}.Activity", Quantity.Percent, Aggregate.First, [C(Drive, ReadingType.Usage, @"^Total Activity$")], n), // seen
        new($"Disk.{n}.ReadRate", Quantity.Throughput, Aggregate.First, [C(Drive, null, @"^Read Rate$")], n),
        new($"Disk.{n}.WriteRate", Quantity.Throughput, Aggregate.First, [C(Drive, null, @"^Write Rate$")], n),
    ];

    private static PropertyRule Rule(string key, Quantity quantity, params ReadingCandidate[] candidates) =>
        new(key, quantity, Aggregate.First, candidates);

    private static PropertyRule Rule(string key, Quantity quantity, Aggregate aggregate, params ReadingCandidate[] candidates) =>
        new(key, quantity, aggregate, candidates);

    private static ReadingCandidate C(SensorRole role, ReadingType? type, string label) => new(role, type, label);
}
