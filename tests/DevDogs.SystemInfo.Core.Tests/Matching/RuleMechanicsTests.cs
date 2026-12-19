using DevDogs.SystemInfo.Core.Hwinfo;
using DevDogs.SystemInfo.Core.Matching;
using DevDogs.SystemInfo.Core.Tests.Fixtures;

namespace DevDogs.SystemInfo.Core.Tests.Matching;

/// <summary>Slots, sums and units, on rules written for the test rather than the built-in ones.</summary>
public class RuleMechanicsTests
{
    private static readonly HwinfoSnapshot ThreeDrivesTwoAdapters = new SnapshotBuilder()
        .Sensor("Drive: Second (S2) [E:]")
        .Reading(ReadingType.Usage, "Total Activity", "%", 20)
        .Reading(ReadingType.Other, "Read Rate", "MB/s", 2)
        .Sensor("Drive: First (S1) [C:]")
        .Reading(ReadingType.Usage, "Total Activity", "%", 10)
        .Reading(ReadingType.Other, "Read Rate", "MB/s", 1)
        .Sensor("Drive: Msft Virtual Disk")
        .Reading(ReadingType.Usage, "Total Activity", "%", 99)
        .Reading(ReadingType.Other, "Read Rate", "MB/s", 500)
        .Sensor("Network: Wi-Fi")
        .Reading(ReadingType.Other, "Current DL rate", "KB/s", 100)
        .Sensor("Network: Ethernet")
        .Reading(ReadingType.Other, "Current DL rate", "KB/s", 1000)
        .Build();

    private static double? Value(HwinfoSnapshot snapshot, PropertyRule rule) =>
        SensorResolver.Resolve(snapshot, [rule]).Properties[rule.Key].Evaluate(i => snapshot.Readings[i].Value);

    private static PropertyRule Rule(string key, Quantity quantity, Aggregate aggregate, SensorRole role, string label, int? slot = null) =>
        new(key, quantity, aggregate, [new ReadingCandidate(role, null, label)], slot);

    [Theory]
    [InlineData(1, 10.0)]
    [InlineData(2, 20.0)]
    public void Slot_reads_only_that_drive_in_letter_order(int slot, double expected)
    {
        Assert.Equal(expected, Value(ThreeDrivesTwoAdapters, Rule("a", Quantity.Percent, Aggregate.First, SensorRole.Drive, "^Total Activity$", slot)));
    }

    [Fact]
    public void Slot_past_the_last_drive_is_unresolved()
    {
        var rule = Rule("a", Quantity.Percent, Aggregate.First, SensorRole.Drive, "^Total Activity$", 3);

        Assert.False(SensorResolver.Resolve(ThreeDrivesTwoAdapters, [rule]).Properties["a"].IsResolved);
        Assert.Null(Value(ThreeDrivesTwoAdapters, rule));
    }

    [Fact]
    public void Sum_adds_every_physical_drive_and_skips_the_virtual_one()
    {
        Assert.Equal(3.0, Value(ThreeDrivesTwoAdapters, Rule("a", Quantity.Throughput, Aggregate.Sum, SensorRole.Drive, "^Read Rate$")));
    }

    [Fact]
    public void Sum_adds_every_adapter_and_converts_to_megabits()
    {
        // (100 + 1000) KB/s x 1024 B x 8 bit = 9,011,200 bit/s
        Assert.Equal(9.0112, Value(ThreeDrivesTwoAdapters, Rule("a", Quantity.Bitrate, Aggregate.Sum, SensorRole.Network, "^Current DL rate$"))!.Value, precision: 9);
    }

    [Theory]
    [InlineData(Quantity.Bitrate, "KB/s", 8.4375, 0.06912)] // 8640 B/s, seen on the owner's Ethernet
    [InlineData(Quantity.Bitrate, "MB/s", 1, 8.388608)]
    [InlineData(Quantity.Bitrate, "Kbps", 1500, 1.5)]
    [InlineData(Quantity.Bitrate, "Mbps", 42, 42)]
    [InlineData(Quantity.Bitrate, "Gbps", 2.5, 2500)]
    [InlineData(Quantity.Throughput, "MB/s", 512, 512)]
    [InlineData(Quantity.Throughput, "KB/s", 2048, 2)]
    [InlineData(Quantity.Throughput, "GB/s", 1.5, 1536)]
    public void Rates_are_published_in_megabits_or_megabytes_per_second(Quantity quantity, string unit, double value, double expected)
    {
        Assert.True(Units.Fits(quantity, unit));
        Assert.Equal(expected, Units.Normalize(quantity, unit, value), precision: 9);
    }

    [Theory]
    [InlineData(Quantity.Throughput, "MB")]
    [InlineData(Quantity.Throughput, "%")]
    [InlineData(Quantity.Bitrate, "MB")]
    public void Totals_and_percentages_do_not_feed_rates(Quantity quantity, string unit)
    {
        Assert.False(Units.Fits(quantity, unit));
    }
}
