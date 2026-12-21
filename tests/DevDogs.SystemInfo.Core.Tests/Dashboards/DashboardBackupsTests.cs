using System.Text;
using DevDogs.SystemInfo.Core.Dashboards;
using DevDogs.SystemInfo.Core.Tests.Updates;
using DevDogs.SystemInfo.Core.Updates;
using static DevDogs.SystemInfo.Core.Tests.Updates.UpdateTestData;

namespace DevDogs.SystemInfo.Core.Tests.Dashboards;

public class DashboardBackupsTests
{
    private static readonly DashboardProduct Product = DashboardProduct.SystemMonitor;
    private static readonly DateTime Now = new(2026, 12, 21, 16, 30, 0, DateTimeKind.Local);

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
        new(Path.Combine("DashTemplates", name), new DateTime(2026, 12, 18, 17, 33, 30), size, null);

    private static byte[] Metadata(string version) =>
        Encoding.UTF8.GetBytes($"{{\r\n  \"Title\": \"System Monitor\",\r\n  \"DashboardVersion\": \"{version}\"\r\n}}");

    /// <summary>A backup as this plugin's and SimHub's own: the dashboard's files at the zip's root.</summary>
    private static byte[] BackupZip(string? version, params (string Name, byte[] Content)[] extra)
    {
        var entries = new List<(string Name, byte[] Content)> { ("System Monitor.djson", Encoding.UTF8.GetBytes("djson " + version)) };
        if (version is not null)
        {
            entries.Add(("System Monitor.djson.metadata", Metadata(version)));
        }

        entries.AddRange(extra);
        return Zip(entries.ToArray());
    }

    /// <summary>A SimHub folder with System Monitor installed at <paramref name="version"/>, with a file only it has.</summary>
    private static TempFolder SimHub(string version)
    {
        var simHub = new TempFolder();
        var installed = Path.Combine(simHub.Path, "DashTemplates", "System Monitor");
        Directory.CreateDirectory(installed);
        File.WriteAllText(Path.Combine(installed, "System Monitor.djson"), "djson " + version);
        File.WriteAllBytes(Path.Combine(installed, "System Monitor.djson.metadata"), Metadata(version));
        File.WriteAllText(Path.Combine(installed, "old-only.txt"), "old");
        return simHub;
    }

    private static string Templates(TempFolder simHub) => Path.Combine(simHub.Path, "DashTemplates");

    private static string Installed(TempFolder simHub) => Path.Combine(Templates(simHub), "System Monitor");

    private static string PutBackup(TempFolder simHub, string name, byte[] zip)
    {
        var path = Path.Combine(Templates(simHub), name);
        File.WriteAllBytes(path, zip);
        return path;
    }

    private static DashboardUpdater Updater(TempFolder simHub, Func<HttpRequestMessage, HttpResponseMessage>? answer = null) =>
        new(
            new HttpClient(new FakeHttp(answer ?? (_ => throw new InvalidOperationException("a restore reads no release")))),
            Product,
            simHub.Path,
            SemVer("1.5.0"),
            () => 42,
            () => Now);

    [Fact]
    public void Find_TakesOnlyThisDashboardsBackupNames()
    {
        using var templates = new TempFolder();
        Directory.CreateDirectory(Path.Combine(templates.Path, "System Monitor"));
        Write(Path.Combine(templates.Path, "System Monitor"), "System Monitor.djson");
        Write(templates.Path, "System Monitor_20261218_173330.zip");
        Write(templates.Path, "System Monitor_20261218_173330_2.zip");
        Write(templates.Path, "System Monitor_20261220_203847.ZIP");
        Write(templates.Path, "system monitor_20261219_101626.zip");

        // look-alikes and other dashboards
        Write(templates.Path, "System Monitor Test_20260904_021151.zip");
        Write(templates.Path, "Trucker Information_20261217_213907.zip");
        Write(templates.Path, "Ultimate ETS2 Dashboard_20260807_011700.zip");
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
            [
                "System Monitor_20261218_173330.zip",
                "System Monitor_20261218_173330_2.zip",
                "System Monitor_20261220_203847.ZIP",
                "system monitor_20261219_101626.zip",
            ],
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
    public void Find_NameWithoutARealDate_IsNotABackup()
    {
        using var templates = new TempFolder();
        Write(templates.Path, "System Monitor_20261399_996199.zip");
        Write(templates.Path, "System Monitor_20261219_101626.zip", size: 1234);

        var backup = Assert.Single(DashboardBackups.Find(templates.Path, Product));

        Assert.Equal("System Monitor_20261219_101626.zip", backup.Name);
        Assert.Equal(1234, backup.Size);
    }

    [Fact]
    public void Find_NoFolder_IsEmpty() =>
        Assert.Empty(DashboardBackups.Find(Path.Combine(Path.GetTempPath(), "ddsysinfo-missing-" + Guid.NewGuid().ToString("N")), Product));

    [Fact]
    public void Find_ReadsTheVersionInEachBackup()
    {
        using var templates = new TempFolder();
        File.WriteAllBytes(Path.Combine(templates.Path, "System Monitor_20261221_155102.zip"), BackupZip("1.2.0"));
        File.WriteAllBytes(Path.Combine(templates.Path, "System Monitor_20261221_161242.zip"), BackupZip("1.3.0-dev.1"));
        File.WriteAllBytes(Path.Combine(templates.Path, "System Monitor_20261220_202322.zip"), BackupZip(null));
        Write(templates.Path, "System Monitor_20261217_213907.zip"); // not a zip

        var found = DashboardBackups.Find(templates.Path, Product);

        Assert.Equal(["1.3.0-dev.1", "1.2.0", null, null], found.Select(b => b.Version?.ToString()));
    }

    [Fact]
    public void Find_ADamagedZip_IsNotLeftOpen()
    {
        using var templates = new TempFolder();
        var path = Path.Combine(templates.Path, "System Monitor_20261221_155102.zip");
        File.WriteAllBytes(path, [0x50, 0x4B, 0x03, 0x04, 1, 2, 3]);

        var backup = Assert.Single(DashboardBackups.Find(templates.Path, Product));

        Assert.Null(backup.Version);
        using (new FileStream(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
        {
            // opened alone: nothing kept it open
        }

        Assert.Equal(new DashboardBackupsDeleted(1, 0, null), DashboardBackups.Delete([backup], File.Delete));
    }

    [Theory]
    [InlineData(new long[0], "None")]
    [InlineData(new long[] { 675_000 }, "1 backup, 660 KB")]
    [InlineData(new long[] { 680_000, 680_000, 680_000, 680_000, 680_000, 680_000, 680_000, 680_000 }, "8 backups, 5.2 MB")]
    [InlineData(new long[] { 1_352_663, 1_352_663, 1_352_663, 1_352_663, 1_352_663, 1_352_663, 1_352_663 }, "7 backups, 9.0 MB")]
    [InlineData(new long[] { 300, 400 }, "2 backups, 1 KB")]
    [InlineData(new long[] { 0 }, "1 backup, 0 KB")]
    [InlineData(new long[] { 1024 * 1024 }, "1 backup, 1.0 MB")]
    [InlineData(new long[] { 3L * 1024 * 1024 * 1024 / 2 }, "1 backup, 1.5 GB")]
    public void Summary_CountAndSize(long[] sizes, string expected) =>
        Assert.Equal(expected, DashboardBackups.Summary(sizes.Select(s => Backup(s)).ToList()));

    [Fact]
    public void When_IsTheSameInEveryLanguage() =>
        Assert.Equal("21 Dec 2026 15:51", DashboardBackups.When(new DateTime(2026, 12, 21, 15, 51, 2)));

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
        Assert.Equal("1 backup, 1 KB", DashboardBackups.Summary(DashboardBackups.Find(templates.Path, Product)));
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

    [Fact]
    public void ReadBackup_TakesTheFilesAtTheRoot()
    {
        var files = DashboardInstall.ReadBackup(
            BackupZip("1.2.0", ("_SHFonts/Font.ttf", [1, 2]), ("JavascriptExtensions/", [])),
            Product);

        Assert.Equal(
            ["System Monitor.djson", "System Monitor.djson.metadata", "_SHFonts/Font.ttf"],
            files.Select(f => f.Name).Order(StringComparer.Ordinal));
    }

    [Fact]
    public void ReadBackup_WithoutTheDashboard_IsRefused() =>
        Assert.Equal(
            "the backup has no System Monitor.djson",
            Assert.Throws<UpdateException>(() => DashboardInstall.ReadBackup(Zip(("System Monitor/System Monitor.djson", [1])), Product)).Message);

    [Fact]
    public void ReadBackup_PathThatClimbs_IsRefused() =>
        Assert.Contains(
            "not a plain file name",
            Assert.Throws<UpdateException>(() => DashboardInstall.ReadBackup(BackupZip("1.2.0", ("../evil.txt", [1])), Product)).Message);

    [Fact]
    public void ReadBackup_Damaged_IsRefused() =>
        Assert.Equal(
            "the backup is damaged",
            Assert.Throws<UpdateException>(() => DashboardInstall.ReadBackup([1, 2, 3], Product)).Message);

    [Fact]
    public void Restore_PutsTheBackupBack_AndKeepsTheInstalledOneAsABackup()
    {
        using var simHub = SimHub("1.3.0");
        PutBackup(simHub, "System Monitor_20261221_155102.zip", BackupZip("1.2.0", ("restored-only.txt", [7]), ("_SHFonts/Restored.ttf", [1])));
        var updater = Updater(simHub);
        var backup = Assert.Single(DashboardBackups.Find(Templates(simHub), Product));

        updater.Restore(backup);

        Assert.Equal(UpdateStage.Installed, updater.Status.Stage);
        Assert.Equal(backup, updater.Status.Restored);
        Assert.Equal("1.2.0", updater.Presence().Version?.ToString());
        Assert.Equal("1.2.0", updater.Status.Presence.Version?.ToString());
        Assert.True(File.Exists(Path.Combine(Installed(simHub), "restored-only.txt")));
        Assert.False(File.Exists(Path.Combine(Installed(simHub), "old-only.txt")));
        Assert.True(File.Exists(backup.Path)); // a restore keeps the backup it used
        Assert.True(File.Exists(Path.Combine(simHub.Path, "DashFonts", "Restored.ttf")));

        var backups = DashboardBackups.Find(Templates(simHub), Product);
        Assert.Equal(["1.3.0", "1.2.0"], backups.Select(b => b.Version?.ToString()));
        Assert.Equal("System Monitor_20261221_163000.zip", Path.GetFileName(updater.Status.Result!.Backup));
        Assert.Equal(
            "Version 1.2.0 is restored from the backup of 21 Dec 2026 15:51, and SimHub shows it already. The one you had is kept as a backup."
                + " Restart SimHub to load the fonts it added.",
            DashboardNotice.Text(updater.Status));
        Assert.True(DashboardNotice.NeedsRestart(updater.Status));
    }

    [Fact]
    public void Restore_ADamagedBackup_LeavesTheDashboardAsItWas()
    {
        using var simHub = SimHub("1.3.0");
        PutBackup(simHub, "System Monitor_20261221_155102.zip", [1, 2, 3]);
        var updater = Updater(simHub);

        updater.Restore(Assert.Single(DashboardBackups.Find(Templates(simHub), Product)));

        Assert.Equal(UpdateStage.InstallFailed, updater.Status.Stage);
        Assert.Equal("Could not restore the backup of 21 Dec 2026 15:51: the backup is damaged.", DashboardNotice.Text(updater.Status));
        Assert.Equal("1.3.0", updater.Presence().Version?.ToString());
        Assert.True(File.Exists(Path.Combine(Installed(simHub), "old-only.txt")));
        Assert.Single(DashboardBackups.Find(Templates(simHub), Product));
    }

    [Fact]
    public void Restore_ABackupNoLongerThere_Fails()
    {
        using var simHub = SimHub("1.3.0");
        var path = PutBackup(simHub, "System Monitor_20261221_155102.zip", BackupZip("1.2.0"));
        var updater = Updater(simHub);
        var backup = Assert.Single(DashboardBackups.Find(Templates(simHub), Product));
        File.Delete(path);

        updater.Restore(backup);

        Assert.Equal(UpdateStage.InstallFailed, updater.Status.Stage);
        Assert.Equal("System Monitor_20261221_155102.zip is no longer in SimHub's DashTemplates folder", updater.Status.Error);
    }

    [Fact]
    public async Task Install_AfterAFailedRestore_ReadsTheChannelAndIsNoRestore()
    {
        using var simHub = SimHub("1.2.0");
        PutBackup(simHub, "System Monitor_20261221_155102.zip", [1, 2, 3]);
        var package = Zip(
            ("System Monitor/System Monitor.djson", Encoding.UTF8.GetBytes("djson 1.3.0")),
            ("System Monitor/System Monitor.djson.metadata", Metadata("1.3.0")));
        var json = ReleaseJson(Product.Source, "v1.3.0", package);
        var updater = Updater(simHub, r => r.RequestUri!.Host == "api.github.com" ? FakeHttp.Json(json) : FakeHttp.Bytes(package));
        updater.Restore(Assert.Single(DashboardBackups.Find(Templates(simHub), Product)));

        await updater.InstallAsync(UpdateChannel.Stable);

        Assert.Equal(UpdateStage.Installed, updater.Status.Stage);
        Assert.Null(updater.Status.Restored);
        Assert.Equal("1.3.0", updater.Presence().Version?.ToString());
        Assert.StartsWith("Version 1.3.0 is installed", DashboardNotice.Text(updater.Status));
    }

    [Fact]
    public void RestoreNotice_WhileRunning_WithAndWithoutAVersion()
    {
        var status = new DashboardStatus(UpdateStage.Installing, DashboardPresence.Missing, null, null, true, UpdateChannel.Stable, null)
        {
            Restored = new DashboardBackup("x.zip", new DateTime(2026, 12, 18, 10, 26, 28), 1, null),
        };

        Assert.Equal("Restoring the dashboard from the backup of 18 Dec 2026 10:26...", DashboardNotice.Text(status));
        Assert.Equal(
            "Restoring pre-release 1.3.0-dev.1 from the backup of 18 Dec 2026 10:26...",
            DashboardNotice.Text(status with { Restored = status.Restored! with { Version = SemVer("1.3.0-dev.1") } }));
    }
}
