using DevDogs.SystemInfo.Core.Hwinfo;
using DevDogs.SystemInfo.Core.Matching;
using DevDogs.SystemInfo.Core.Tests.Fixtures;

namespace DevDogs.SystemInfo.Core.Tests.Matching;

public class SensorClassifierTests
{
    private static SensorClassifier Classify(HwinfoSnapshot snapshot) => new(snapshot.Sensors);

    [Fact]
    public void Owner_pc_has_three_physical_drives_in_letter_order_without_the_virtual_disk()
    {
        var classifier = Classify(Fixture.IntelAmdGpu);

        Assert.Equal(
            ["Drive: EDILOCA EN705 1TB (SERIAL) [C:]", "Drive: BBR2TBNV3A (SERIAL) [D:]", "Drive: EDILOCA EN600Pro 2TB (SERIAL) [D:]"],
            classifier.Sensors(SensorRole.Drive).Select(s => s.Name));
        Assert.Equal(
            [new DriveDescription("EDILOCA EN705 1TB", "C:"), new("BBR2TBNV3A", "D:"), new("EDILOCA EN600Pro 2TB", "D:")],
            classifier.Drives);
    }

    [Fact]
    public void Owner_pc_has_both_network_adapters()
    {
        Assert.Equal(
            ["Network: Intel Wi-Fi 6E AX211 160MHz", "Network: RealTek Semiconductor RTL8125 Gaming 2.5GbE Family Ethernet Controller"],
            Classify(Fixture.IntelAmdGpu).Sensors(SensorRole.Network).Select(s => s.Name));
    }

    [Fact]
    public void Drives_and_adapters_are_not_board_sensors()
    {
        var board = Classify(Fixture.IntelAmdGpu).Sensors(SensorRole.Board).Select(s => s.Name).ToList();

        Assert.DoesNotContain(board, n => n.StartsWith("Drive: ") || n.StartsWith("Network: "));
        Assert.Contains("S.M.A.R.T.: EDILOCA EN705 1TB (SERIAL) [C:]", board);
    }

    [Fact]
    public void Drives_sort_by_first_letter_with_unlettered_ones_last()
    {
        var snapshot = new SnapshotBuilder()
            .Sensor("Drive: Samsung SSD 990 PRO 2TB (S7KHNJ0X) [E:]")
            .Sensor("Drive: WDC WD40EZAX (WD-WX12)")
            .Sensor("Drive: Crucial T700 (2345E8) [D:, F:]")
            .Sensor("Drive: Kingston KC3000 (50026B76) [C:]")
            .Build();

        Assert.Equal(
            [new DriveDescription("Kingston KC3000", "C:"), new("Crucial T700", "D: F:"), new("Samsung SSD 990 PRO 2TB", "E:"), new("WDC WD40EZAX", "")],
            Classify(snapshot).Drives);
    }

    [Fact]
    public void Drive_without_serial_or_letter_keeps_its_whole_name_as_model()
    {
        var snapshot = new SnapshotBuilder().Sensor("Drive: Samsung Portable SSD T7").Build();

        Assert.Equal([new DriveDescription("Samsung Portable SSD T7", "")], Classify(snapshot).Drives);
    }

    [Theory]
    [InlineData("Drive: Msft Virtual Disk")]
    [InlineData("Drive: VMware Virtual disk (6000c29) [V:]")]
    public void Virtual_disks_are_left_out(string name)
    {
        var classifier = Classify(new SnapshotBuilder().Sensor(name).Build());

        Assert.Empty(classifier.Sensors(SensorRole.Drive));
        Assert.Empty(classifier.Drives);
        Assert.Empty(classifier.Sensors(SensorRole.Board));
    }
}
