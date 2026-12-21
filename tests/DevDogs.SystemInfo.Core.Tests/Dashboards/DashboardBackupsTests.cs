using DevDogs.SystemInfo.Core.Dashboards;
using DevDogs.SystemInfo.Core.Tests.Updates;

namespace DevDogs.SystemInfo.Core.Tests.Dashboards;

public class DashboardBackupsTests
{
    private static readonly DashboardProduct Product = DashboardProduct.SystemMonitor;

    /// <summary>Writes a file of <paramref name="size"/> bytes in <paramref name="folder"/>.</summary>
    private static string Write(string folder, string name, int size = 10, DateTime? writeTime = null)
    {
        var path = Path.Combine(folder, name);
        File.WriteAllBytes(path, new byte[size]);
        if (writeTime is { } time)
        {
            File.SetLastWriteTime(path, time);
        }

        return path;
    }

    private static DashboardBackup Backup(long size, string name = "System Monitor_20261218_173330.zip") =>
        new(Path.Combine("DashTemplates", name), new DateTime(2026, 12, 18, 17, 33, 30), size);

    [Fact]
    public void Find_TakesOnlyThisDashboardsBackupNames()
    {
        using var templates = new TempFolder();
        Directory.CreateDirectory(Path.Combine(templates.Path, "System Monitor"));
        Write(Path.Combine(templates.Path, "System Monitor"), "System Monitor.djson");
        Write(templates.Path, "System Monitor_20261218_173330.zip");
        Write(templates.Path, "System Monitor_20261218_173330_2.zip");
        Write(templates.Path, "System Monitor_20261220_203847.ZIP");

        // look-alikes and other dashboards
        Write(templates.Path, "System Monitor Test_20260904_021151.zip");
        Write(templates.Path, "Trucker Information_20261217_213907.zip");
        Write(templates.Path, "Ultimate ETS2 Dashboard_20260807_011700.zip");
        Write(templates.Path, "system monitor_20261219_101626.zip");
        Write(templates.Path, "System Monitor_20261219.zip");
        Write(templates.Path, "System Monitor_2026121_110157.zip");
        Write(templates.Path, "System Monitor_20261219_110157_.zip");
        Write(templates.Path, "System Monitor_20261219_110157_x.zip");
        Write(templates.Path, "System Monitor_20261219_110157.zip.bak");
        Write(templates.Path, "System Monitor_20261219_110157.simhubdash");
        Write(templates.Path, "System Monitor_๒๐๒๖๑๒๑๙_๑๑๐๑๕๗.zip"); // Thai digits
        Directory.CreateDirectory(Path.Combine(templates.Path, "System Monitor_20261219_215314.zip"));
        Directory.CreateDirectory(Path.Combine(templates.Path, "System Monitor.5.update-old"));

        var found = DashboardBackups.Find(templates.Path, Product);

        Assert.Equal(
            ["System Monitor_20261218_173330.zip", "System Monitor_20261218_173330_2.zip", "System Monitor_20261220_203847.ZIP"],
            found.Select(b => b.Name).Order(StringComparer.Ordinal));
        Assert.All(found, b => Assert.Equal(templates.Path, Path.GetDirectoryName(b.Path)));
    }

    [Fact]
    public void Find_NewestFirstByTheTimeInTheName()
    {
        using var templates = new TempFolder();
        var early = new DateTime(2020, 1, 1);
        Write(templates.Path, "System Monitor_20261218_173330.zip", writeTime: early.AddDays(3));
        Write(templates.Path, "System Monitor_20261220_081602.zip", writeTime: early.AddDays(2));
        Write(templates.Path, "System Monitor_20261218_173330_2.zip", writeTime: early.AddDays(1));
        Write(templates.Path, "System Monitor_20261219_215314.zip", writeTime: early);

        var found = DashboardBackups.Find(templates.Path, Product);

        Assert.Equal(
            [
                "System Monitor_20261220_081602.zip",
                "System Monitor_20261219_215314.zip",
                "System Monitor_20261218_173330_2.zip",
                "System Monitor_20261218_173330.zip",
            ],
            found.Select(b => b.Name));
        Assert.Equal(new DateTime(2026, 12, 20, 8, 16, 2), found[0].Time);
    }

    [Fact]
    public void Find_NameWithoutARealDate_TakesTheWriteTimeAndSize()
    {
        using var templates = new TempFolder();
        var written = new DateTime(2026, 12, 19, 10, 16, 26);
        Write(templates.Path, "System Monitor_20261399_996199.zip", size: 1234, writeTime: written);

        var backup = Assert.Single(DashboardBackups.Find(templates.Path, Product));

        Assert.Equal(written, backup.Time);
        Assert.Equal(1234, backup.Size);
    }

    [Fact]
    public void Find_NoFolder_IsEmpty() =>
        Assert.Empty(DashboardBackups.Find(Path.Combine(Path.GetTempPath(), "ddsysinfo-missing-" + Guid.NewGuid().ToString("N")), Product));

    [Theory]
    [InlineData(new long[0], "None")]
    [InlineData(new long[] { 1_340_000 }, "1 zip, 1.3 MB")]
    [InlineData(new long[] { 1_352_663, 1_352_663, 1_352_663, 1_352_663, 1_352_663, 1_352_663, 1_352_663 }, "7 zips, 9.0 MB")]
    [InlineData(new long[] { 674_000 }, "1 zip, 659 KB")]
    [InlineData(new long[] { 300, 400 }, "2 zips, 1 KB")]
    [InlineData(new long[] { 0 }, "1 zip, 0 KB")]
    [InlineData(new long[] { 1024 * 1024 }, "1 zip, 1.0 MB")]
    [InlineData(new long[] { 3L * 1024 * 1024 * 1024 / 2 }, "1 zip, 1.5 GB")]
    public void Summary_CountAndSize(long[] sizes, string expected) =>
        Assert.Equal(expected, DashboardBackups.Summary(sizes.Select(s => Backup(s)).ToList()));

    [Fact]
    public void Delete_KeepsAFileThatFailsAndDeletesTheRest()
    {
        using var templates = new TempFolder();
        Write(templates.Path, "System Monitor_20261218_173330.zip");
        Write(templates.Path, "System Monitor_20261219_101626.zip");
        Write(templates.Path, "System Monitor_20261220_081602.zip");
        var backups = DashboardBackups.Find(templates.Path, Product);
        var asked = new List<string>();

        var result = DashboardBackups.Delete(backups, path =>
        {
            asked.Add(Path.GetFileName(path));
            if (path.Contains("20261219", StringComparison.Ordinal))
            {
                throw new IOException("The process cannot access the file because it is being used by another process.");
            }

            File.Delete(path);
        });

        Assert.Equal(3, asked.Count);
        Assert.Equal(new DashboardBackupsDeleted(
            2, 1, "System Monitor_20261219_101626.zip: The process cannot access the file because it is being used by another process."), result);
        Assert.Equal(["System Monitor_20261219_101626.zip"], templates.Names());
        Assert.Equal("1 zip, 1 KB", DashboardBackups.Summary(DashboardBackups.Find(templates.Path, Product)));
    }

    [Fact]
    public void Delete_FileStillThereAfterTheDeleter_IsKept()
    {
        using var templates = new TempFolder();
        Write(templates.Path, "System Monitor_20261218_173330.zip");

        var result = DashboardBackups.Delete(DashboardBackups.Find(templates.Path, Product), _ => { });

        Assert.Equal(new DashboardBackupsDeleted(0, 1, "System Monitor_20261218_173330.zip: it is still there"), result);
        Assert.Single(templates.Names());
    }

    [Fact]
    public void Delete_FileAlreadyGone_CountsAsDeletedWithoutTheDeleter()
    {
        using var templates = new TempFolder();
        var path = Write(templates.Path, "System Monitor_20261218_173330.zip");
        var backups = DashboardBackups.Find(templates.Path, Product);
        File.Delete(path);

        var result = DashboardBackups.Delete(backups, _ => throw new InvalidOperationException("not called"));

        Assert.Equal(new DashboardBackupsDeleted(1, 0, null), result);
    }
}
