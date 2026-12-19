using DevDogs.SystemInfo.Core.Hardware;
using DevDogs.SystemInfo.Core.Hwinfo;
using DevDogs.SystemInfo.Core.Matching;
using DevDogs.SystemInfo.Core.Publishing;
using DevDogs.SystemInfo.Core.Tests.Fixtures;
using DevDogs.SystemInfo.Core.Tests.Hwinfo;
using P = DevDogs.SystemInfo.Core.Publishing.PublishedProperties;

namespace DevDogs.SystemInfo.Core.Tests.Publishing;

public class SystemInfoMonitorTests
{
    private static readonly HwinfoSnapshot Snapshot = Fixture.IntelAmdGpu;
    private static readonly StaticHardware OwnerPc = new(
        [new DisplayAdapter("AMD Radeon RX 9070 XT", 17_095_983_104)],
        Enumerable.Repeat(new MemoryModule(16UL << 30, 26, 3200), 4).ToList());

    private readonly FakeOpener _opener = new();
    private readonly List<bool> _events = [];
    private TimeSpan _now = TimeSpan.Zero;
    private Dictionary<string, ReadingSelector> _overrides = [];

    private SystemInfoMonitor Start()
    {
        var monitor = new SystemInfoMonitor(new HwinfoConnection(_opener, () => _now), () => _overrides, now: () => _now) { Hardware = OwnerPc };
        monitor.ConnectionChanged += _events.Add;
        return monitor;
    }

    private const string Enhanced = "CPU [#0]: Intel Core i5-14600K: Enhanced";

    /// <summary>Value of a reading; <paramref name="sensor"/> disambiguates labels that several sensors share (CPU Package).</summary>
    private static double Reading(string label, string? sensor = null) => Snapshot.Readings
        .First(r => r.Label == label && (sensor is null || Snapshot.Sensors[r.SensorIndex].Name == sensor)).Value;

    private static HwinfoSnapshot With(HwinfoSnapshot snapshot, string label, double value, long pollTime) => snapshot with
    {
        Header = snapshot.Header with { PollTime = pollTime },
        Readings = snapshot.Readings.Select(r => r.Label == label ? r with { Value = value } : r).ToList(),
    };

    [Fact]
    public void Starts_disconnected_with_every_key_present()
    {
        using var monitor = Start();

        Assert.Equal(P.Keys.Count, monitor.Values.Count);
        Assert.Equal(false, monitor.Values[P.Connected]);
        Assert.All(P.Keys.Where(k => k != P.Connected), k => Assert.Null(monitor.Values[k]));
    }

    [Fact]
    public void Publishes_readings_names_and_derived_values_once_connected()
    {
        _opener.Next = new FakeSharedMemory(Fixture.ToBlock(Snapshot));
        using var monitor = Start();

        monitor.Tick();
        var v = monitor.Values;

        Assert.Equal(true, v[P.Connected]);
        Assert.Equal([true], _events);
        Assert.Equal("Intel Core i5-14600K", v[P.CpuName]);
        Assert.Equal("AMD Radeon RX 9070 XT", v[P.GpuName]);
        Assert.Equal(Reading("CPU Package", Enhanced), v["CPU.Temperature"]);
        Assert.Equal(Reading("Physical Memory Used") + Reading("Physical Memory Available"), v[P.RamTotal]);
        Assert.Equal(Reading("Memory Clock") * 2, v[P.RamSpeed]);
        Assert.Equal(16_304, (double)v[P.VramTotal]!, precision: 0);
        Assert.Equal(Reading("GPU D3D Memory Dedicated") / 16_304.0 * 100, (double)v[P.VramLoad]!, precision: 2);
        Assert.Equal("DDR4", v[P.RamType]);
        Assert.Equal(3200, v[P.RamRatedSpeed]);
        Assert.Equal("DDR4-3200", v[P.RamSpec]);
        Assert.Equal("64 GB DDR4-3200", v[P.RamDescription]);
        Assert.DoesNotContain("RAM.Clock", v.Keys);
    }

    [Fact]
    public void Network_scale_holds_the_last_minutes_peak_rounded_up()
    {
        // Both adapters at 6000 KB/s up: 2 x 6000 x 1024 x 8 bit = 98.3 Mbps.
        var memory = new FakeSharedMemory(Fixture.ToBlock(With(Snapshot, "Current UP rate", 6000, Snapshot.Header.PollTime)));
        _opener.Next = memory;
        using var monitor = Start();
        monitor.Tick();
        Assert.Equal(98.304, (double)monitor.Values[P.NetworkUpload]!, precision: 9);
        Assert.Equal(100.0, monitor.Values[P.NetworkScale]);

        _now += TimeSpan.FromSeconds(30);
        memory.Bytes = Fixture.ToBlock(With(Snapshot, "Current UP rate", 10, Snapshot.Header.PollTime + 30));
        monitor.Tick();
        Assert.Equal(100.0, monitor.Values[P.NetworkScale]);

        _now += TimeSpan.FromSeconds(30);
        memory.Bytes = Fixture.ToBlock(With(Snapshot, "Current UP rate", 10, Snapshot.Header.PollTime + 60));
        monitor.Tick();
        Assert.Equal(1.0, monitor.Values[P.NetworkScale]);
    }

    /// <summary>The fixture with RTSS showing these framerates, stamped as HWiNFO update <paramref name="pollTime"/>.</summary>
    private static byte[] Rtss(double fps, double low1, double low01, long pollTime)
    {
        var values = new Dictionary<string, double> { ["Framerate"] = fps, ["Framerate 1% Low"] = low1, ["Framerate 0.1% Low"] = low01 };
        return Fixture.ToBlock(Snapshot with
        {
            Header = Snapshot.Header with { PollTime = pollTime },
            Readings = Snapshot.Readings
                .Select(r => Snapshot.Sensors[r.SensorIndex].Name == "RTSS" && values.TryGetValue(r.Label, out var v) ? r with { Value = v } : r)
                .ToList(),
        });
    }

    [Fact]
    public void Frame_times_are_the_fps_values_in_milliseconds()
    {
        _opener.Next = new FakeSharedMemory(Rtss(fps: 50, low1: 40, low01: 32, Snapshot.Header.PollTime));
        using var monitor = Start();

        monitor.Tick();
        var v = monitor.Values;

        Assert.Equal(32.0, v[P.FpsLow01]);
        Assert.Equal(20.0, v[P.FrameTimeAverage]);
        Assert.Equal(25.0, v[P.FrameTimeHigh1]);
        Assert.Equal(31.25, v[P.FrameTimeHigh01]);
        Assert.Equal(0, v[P.StutterCount]);
    }

    /// <summary>The fixture with RTSS rendering but leaving its lows at 0 (owner's PC, 2026-12-19) and PresentMon's 1% low set.</summary>
    private static byte[] RtssWithoutLows(double fps, double presentMonLow1)
    {
        var snapshot = Snapshot with
        {
            Readings = Snapshot.Readings
                .Select(r => (Snapshot.Sensors[r.SensorIndex].Name, r.Label) switch
                {
                    ("RTSS", "Framerate") => r with { Value = fps },
                    ("RTSS", "Framerate 1% Low" or "Framerate 0.1% Low") => r with { Value = 0 },
                    ("PresentMon", "Framerate Presented (1% low)") => r with { Value = presentMonLow1 },
                    _ => r,
                })
                .ToList(),
        };
        return Fixture.ToBlock(snapshot);
    }

    private static double PresentMon(string label) => Reading(label, "PresentMon");

    [Fact]
    public void Fps_values_come_from_PresentMon_when_RTSS_renders_without_lows()
    {
        _opener.Next = new FakeSharedMemory(RtssWithoutLows(fps: 40, presentMonLow1: 45));
        using var monitor = Start();

        monitor.Tick();
        var v = monitor.Values;

        // All three from PresentMon, never RTSS's 40 FPS against PresentMon's lows.
        Assert.Equal(PresentMon("Framerate Presented (avg)"), v[P.FpsCurrent]);
        Assert.Equal(45.0, v[P.FpsLow1]);
        Assert.Equal(PresentMon("Framerate Presented (0.1% low)"), v[P.FpsLow01]);
        Assert.Equal(1000 / 45.0, v[P.FrameTimeHigh1]);
        Assert.Equal(0, v[P.StutterCount]);
        Assert.DoesNotContain(FramerateSource.PresentMonCurrent, v.Keys);
    }

    [Fact]
    public void Fps_values_stay_on_RTSS_when_PresentMon_has_no_lows_either()
    {
        _opener.Next = new FakeSharedMemory(RtssWithoutLows(fps: 40, presentMonLow1: 0));
        using var monitor = Start();

        monitor.Tick();
        var v = monitor.Values;

        Assert.Equal(40.0, v[P.FpsCurrent]);
        Assert.Equal(0.0, v[P.FpsLow1]);
        Assert.Null(v[P.FrameTimeHigh1]);
    }

    [Fact]
    public void Fps_values_stay_on_RTSS_when_an_fps_property_is_overridden()
    {
        var rtss = Snapshot.Sensors.First(s => s.Name == "RTSS");
        _overrides = new() { [P.FpsLow1] = new ReadingSelector(rtss.Name, rtss.Instance, "Framerate 1% Low") };
        _opener.Next = new FakeSharedMemory(RtssWithoutLows(fps: 40, presentMonLow1: 45));
        using var monitor = Start();

        monitor.Tick();
        var v = monitor.Values;

        Assert.Equal(40.0, v[P.FpsCurrent]);
        Assert.Equal(0.0, v[P.FpsLow1]);
    }

    [Fact]
    public void Frame_times_are_empty_while_RTSS_renders_nothing()
    {
        // The recorded fixture: RTSS running, no game hooked, every framerate 0 (its Frame Time keeps an old value).
        _opener.Next = new FakeSharedMemory(Fixture.ToBlock(Snapshot));
        using var monitor = Start();

        monitor.Tick();
        var v = monitor.Values;

        Assert.Equal(0.0, v["FPS.Current"]);
        Assert.Null(v[P.FrameTimeAverage]);
        Assert.Null(v[P.FrameTimeHigh1]);
        Assert.Null(v[P.FrameTimeHigh01]);
        Assert.Equal(0, v[P.StutterCount]);
    }

    [Fact]
    public void Stutter_count_holds_each_hitchy_update_for_a_minute()
    {
        var poll = Snapshot.Header.PollTime;
        var memory = new FakeSharedMemory(Rtss(fps: 50, low1: 30, low01: 12, poll));
        _opener.Next = memory;
        using var monitor = Start();
        monitor.Tick();
        Assert.Equal(1, monitor.Values[P.StutterCount]);

        // Recomputing the same HWiNFO update (new hardware facts) must not count it twice.
        monitor.Hardware = OwnerPc;
        monitor.Tick();
        Assert.Equal(1, monitor.Values[P.StutterCount]);

        _now += TimeSpan.FromSeconds(2);
        memory.Bytes = Rtss(fps: 50, low1: 30, low01: 20, poll + 2);
        monitor.Tick();
        Assert.Equal(2, monitor.Values[P.StutterCount]);

        _now += TimeSpan.FromSeconds(58);
        memory.Bytes = Rtss(fps: 50, low1: 48, low01: 45, poll + 60);
        monitor.Tick();
        Assert.Equal(1, monitor.Values[P.StutterCount]);

        _now += TimeSpan.FromSeconds(2);
        memory.Bytes = Rtss(fps: 50, low1: 48, low01: 45, poll + 62);
        monitor.Tick();
        Assert.Equal(0, monitor.Values[P.StutterCount]);
    }

    [Fact]
    public void Stutter_count_is_empty_without_RTSS_or_PresentMon()
    {
        var fpsSensors = Snapshot.Sensors.Where(s => s.Name is "RTSS" or "PresentMon").Select(s => s.Index).ToHashSet();
        _opener.Next = new FakeSharedMemory(Fixture.ToBlock(Snapshot with
        {
            Readings = Snapshot.Readings.Where(r => !fpsSensors.Contains(r.SensorIndex)).ToList(),
        }));
        using var monitor = Start();

        monitor.Tick();

        Assert.Equal(true, monitor.Values[P.Connected]);
        Assert.Null(monitor.Values[P.StutterCount]);
        Assert.Null(monitor.Values[P.FrameTimeAverage]);
    }

    [Fact]
    public void Publishes_drive_slots_in_letter_order_and_leaves_the_spare_slot_empty()
    {
        _opener.Next = new FakeSharedMemory(Fixture.ToBlock(Snapshot));
        using var monitor = Start();

        monitor.Tick();
        var v = monitor.Values;

        Assert.Equal(3, v[P.DiskCount]);
        Assert.Equal(["C:", "D:", "D:", null], Enumerable.Range(1, 4).Select(n => v[P.DiskLetter(n)]));
        Assert.Equal("EDILOCA EN705 1TB", v[P.DiskName(1)]);
        Assert.Equal(Reading("Total Activity", "Drive: EDILOCA EN705 1TB (SERIAL) [C:]"), v["Disk.1.Activity"]);
        Assert.Null(v[P.DiskName(4)]);
        Assert.Null(v["Disk.4.Activity"]);
    }

    [Fact]
    public void Skips_reading_until_HWiNFO_stamps_a_new_update()
    {
        var memory = new FakeSharedMemory(Fixture.ToBlock(Snapshot));
        _opener.Next = memory;
        using var monitor = Start();
        monitor.Tick();

        // Same poll time: value changed in memory but HWiNFO hasn't finished an update yet.
        memory.Bytes = Fixture.ToBlock(With(Snapshot, "CPU Package", 99, Snapshot.Header.PollTime));
        monitor.Tick();
        Assert.Equal(Reading("CPU Package", Enhanced), monitor.Values["CPU.Temperature"]);

        memory.Bytes = Fixture.ToBlock(With(Snapshot, "CPU Package", 99, Snapshot.Header.PollTime + 2));
        monitor.Tick();
        Assert.Equal(99.0, monitor.Values["CPU.Temperature"]);
    }

    [Fact]
    public void HWiNFO_closing_clears_values_and_reconnects_later()
    {
        var memory = new FakeSharedMemory(Fixture.ToBlock(Snapshot));
        _opener.Next = memory;
        using var monitor = Start();
        monitor.Tick();

        memory.Bytes = HeaderBytes.Build(HwinfoHeader.DeadSignature);
        monitor.Tick();
        Assert.Equal(false, monitor.Values[P.Connected]);
        Assert.Null(monitor.Values["GPU.HotSpot"]);
        Assert.Null(monitor.Resolution);

        _opener.Next = new FakeSharedMemory(Fixture.ToBlock(Snapshot));
        _now += HwinfoConnection.RetryInterval;
        monitor.Tick();
        Assert.Equal(true, monitor.Values[P.Connected]);
        Assert.Equal([true, false, true], _events);
    }

    [Fact]
    public void Rebinds_when_a_reading_moved_under_the_same_layout()
    {
        var memory = new FakeSharedMemory(Fixture.ToBlock(Snapshot));
        _opener.Next = memory;
        using var monitor = Start();
        monitor.Tick();

        // Swap two readings' slots (same counts, different IDs at the bound index), as after a HWiNFO restart.
        var hotSpot = Snapshot.Readings.Single(r => r.Label == "GPU Hot Spot Temperature");
        var gpuTemp = Snapshot.Readings.Single(r => r.Label == "GPU Temperature");
        var swapped = Snapshot with
        {
            Header = Snapshot.Header with { PollTime = Snapshot.Header.PollTime + 2 },
            Readings = Snapshot.Readings
                .Select(r => r.Index == hotSpot.Index ? gpuTemp with { Index = r.Index }
                           : r.Index == gpuTemp.Index ? hotSpot with { Index = r.Index } : r)
                .ToList(),
        };
        memory.Bytes = Fixture.ToBlock(swapped);
        monitor.Tick();

        Assert.Equal(hotSpot.Value, monitor.Values["GPU.HotSpot"]);
        Assert.Equal(gpuTemp.Index, monitor.Resolution!.Properties["GPU.HotSpot"].Readings.Single().Index);
    }

    [Fact]
    public void Invalidate_applies_changed_overrides_on_the_next_tick()
    {
        _opener.Next = new FakeSharedMemory(Fixture.ToBlock(Snapshot));
        using var monitor = Start();
        monitor.Tick();

        _overrides = new() { ["CPU.Temperature"] = new("CPU [#0]: Intel Core i5-14600K: DTS", 0, "Core Max") };
        monitor.Invalidate();
        monitor.Tick();

        var property = monitor.Resolution!.Properties["CPU.Temperature"];
        Assert.Equal(ResolutionSource.Override, property.Source);
        Assert.Equal(Reading("Core Max"), monitor.Values["CPU.Temperature"]);
    }
}
