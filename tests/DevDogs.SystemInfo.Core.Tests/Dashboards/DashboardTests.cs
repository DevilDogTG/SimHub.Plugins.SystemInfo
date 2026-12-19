using System.Net;
using System.Text;
using DevDogs.SystemInfo.Core.Dashboards;
using DevDogs.SystemInfo.Core.Tests.Updates;
using DevDogs.SystemInfo.Core.Updates;
using static DevDogs.SystemInfo.Core.Tests.Updates.UpdateTestData;

namespace DevDogs.SystemInfo.Core.Tests.Dashboards;

public class DashboardTests
{
    private static readonly DashboardProduct Product = DashboardProduct.SystemMonitor;
    private const string LatestUrl = "https://api.github.com/repos/DevilDogTG/SimHub.Dashboard.SystemMonitor/releases/latest";

    private static byte[] Metadata(string version) =>
        Encoding.UTF8.GetBytes($"{{\r\n  \"Title\": \"System Monitor\",\r\n  \"DashboardVersion\": \"{version}\"\r\n}}");

    /// <summary>A <c>.simhubdash</c> as <c>git archive ... :src</c> writes it.</summary>
    private static byte[] Package(string version, params (string Name, byte[] Content)[] extra) =>
        Zip(new[]
        {
            ("System Monitor/System Monitor.djson", Encoding.UTF8.GetBytes("{\"v\":\"" + version + "\"}")),
            ("System Monitor/System Monitor.djson.metadata", Metadata(version)),
            ("System Monitor/_SHFonts/DroidSans.ttf", Encoding.UTF8.GetBytes("font")),
        }.Concat(extra).ToArray());

    /// <summary>A SimHub folder with <c>DashTemplates</c>, and the dashboard installed at <paramref name="installed"/> when given.</summary>
    private static TempFolder SimHub(string? installed = null)
    {
        var folder = new TempFolder();
        var templates = Path.Combine(folder.Path, "DashTemplates");
        Directory.CreateDirectory(templates);
        if (installed is not null)
        {
            var dash = Path.Combine(templates, "System Monitor");
            Directory.CreateDirectory(dash);
            File.WriteAllText(Path.Combine(dash, "System Monitor.djson"), "{\"v\":\"old\"}");
            File.WriteAllBytes(Path.Combine(dash, "System Monitor.djson.metadata"), Metadata(installed));
        }

        return folder;
    }

    private static string Release(string tag, byte[] package, bool prerelease = false) =>
        ReleaseJson(Product.Source, tag, package, prerelease: prerelease);

    private static (DashboardUpdater Updater, FakeHttp Http) Create(TempFolder simHub, Func<HttpRequestMessage, HttpResponseMessage> answer)
    {
        var http = new FakeHttp(answer);
        var updater = new DashboardUpdater(new HttpClient(http), Product, simHub.Path, SemVer("1.1.0"), () => 7, () => new DateTime(2026, 12, 10, 9, 30, 0));
        return (updater, http);
    }

    private static Func<HttpRequestMessage, HttpResponseMessage> GitHub(string json, byte[] package) =>
        r => r.RequestUri!.Host == "api.github.com" ? FakeHttp.Json(json) : FakeHttp.Bytes(package);

    [Fact]
    public void Product_NamesThePackageAsTheDashboardRepoReleasesIt() =>
        Assert.Equal("System.Monitor.v1.0.0.simhubdash", Product.Source.PackageName(SemVer("1.0.0")));

    [Theory]
    [InlineData(null, DashboardPresenceKind.Missing, null)]
    [InlineData("1.0.0", DashboardPresenceKind.Installed, "1.0.0")]
    [InlineData("", DashboardPresenceKind.Installed, null)]
    public void Presence_ReadsFolderAndVersion(string? installed, DashboardPresenceKind kind, string? version)
    {
        using var simHub = SimHub(installed);

        var presence = DashboardInstall.Presence(Path.Combine(simHub.Path, "DashTemplates"), Product);

        Assert.Equal(kind, presence.Kind);
        Assert.Equal(version, presence.Version?.ToString());
    }

    [Fact]
    public void ReadVersion_WithByteOrderMark() =>
        Assert.Equal("1.2.0", DashboardInstall.ReadVersion("﻿{\"DashboardVersion\":\"1.2.0\"}")!.ToString());

    [Fact]
    public void Read_FilesOutsideTheDashboardFolder_Throws()
    {
        var package = Package("1.0.0", ("Other/x.txt", [1]));

        var ex = Assert.Throws<UpdateException>(() => DashboardInstall.Read(package, Product, SemVer("1.0.0")));
        Assert.Contains("outside the System Monitor folder", ex.Message);
    }

    [Fact]
    public void Read_PathThatClimbs_Throws() =>
        Assert.Throws<UpdateException>(() => DashboardInstall.Read(Package("1.0.0", ("System Monitor/../evil.txt", [1])), Product, SemVer("1.0.0")));

    [Fact]
    public void Read_OtherVersionInside_Throws()
    {
        var ex = Assert.Throws<UpdateException>(() => DashboardInstall.Read(Package("1.0.0"), Product, SemVer("1.0.1")));
        Assert.Equal("the package is version 1.0.0, the release is 1.0.1", ex.Message);
    }

    [Fact]
    public async Task Check_Missing_OffersAFirstInstall()
    {
        using var simHub = SimHub();
        var (updater, http) = Create(simHub, _ => FakeHttp.Json(Release("v1.0.0", Package("1.0.0"))));

        await updater.CheckAsync(UpdateChannel.Stable, manual: false);

        Assert.Equal(UpdateStage.Available, updater.Status.Stage);
        Assert.True(updater.Status.IsFirstInstall);
        Assert.Equal("Version 1.0.0 can be installed.", DashboardNotice.Text(updater.Status));
        Assert.Equal(LatestUrl, Assert.Single(http.Requests).RequestUri!.ToString());
    }

    [Theory]
    [InlineData("1.0.0", "v1.0.0", UpdateStage.UpToDate)]
    [InlineData("1.0.0", "v1.1.0", UpdateStage.Available)]
    [InlineData("", "v1.0.0", UpdateStage.Available)]
    public async Task Check_Installed_ComparesVersions(string installed, string tag, UpdateStage stage)
    {
        using var simHub = SimHub(installed);
        var (updater, _) = Create(simHub, _ => FakeHttp.Json(Release(tag, Package(tag.TrimStart('v')))));

        await updater.CheckAsync(UpdateChannel.Stable, manual: true);

        Assert.Equal(stage, updater.Status.Stage);
    }

    [Fact]
    public async Task Check_NoReleaseYet_SaysSoWhenAsked()
    {
        using var simHub = SimHub();
        var (updater, _) = Create(simHub, _ => FakeHttp.Status(HttpStatusCode.NotFound));

        await updater.CheckAsync(UpdateChannel.Stable, manual: true);

        Assert.Equal(UpdateStage.UpToDate, updater.Status.Stage);
        Assert.Equal("No release of the dashboard is published yet.", DashboardNotice.Text(updater.Status));
    }

    [Fact]
    public async Task Install_First_PutsTheDashboardAndFontsInPlace()
    {
        using var simHub = SimHub();
        var package = Package("1.0.0");
        var (updater, _) = Create(simHub, GitHub(Release("v1.0.0", package), package));
        await updater.CheckAsync(UpdateChannel.Stable, manual: false);

        await updater.InstallAsync(UpdateChannel.Stable);

        Assert.Equal(UpdateStage.Installed, updater.Status.Stage);
        Assert.Null(updater.Status.Result!.Backup);
        Assert.Equal(["DroidSans.ttf"], updater.Status.Result.FontsAdded);
        Assert.True(DashboardNotice.NeedsRestart(updater.Status));
        Assert.True(File.Exists(Path.Combine(simHub.Path, "DashTemplates", "System Monitor", "_SHFonts", "DroidSans.ttf")));
        Assert.True(File.Exists(Path.Combine(simHub.Path, "DashFonts", "DroidSans.ttf")));
        Assert.Equal("1.0.0", updater.Presence().Version?.ToString());
    }

    [Fact]
    public async Task Install_Update_KeepsABackupAndReplacesTheFolder()
    {
        using var simHub = SimHub("1.0.0");
        Directory.CreateDirectory(Path.Combine(simHub.Path, "DashFonts"));
        File.WriteAllText(Path.Combine(simHub.Path, "DashFonts", "DroidSans.ttf"), "mine");
        var package = Package("1.1.0");
        var (updater, _) = Create(simHub, GitHub(Release("v1.1.0", package), package));

        await updater.InstallAsync(UpdateChannel.Stable); // without a check first: reads the release itself

        Assert.Equal(UpdateStage.Installed, updater.Status.Stage);
        Assert.Equal("System Monitor_20261210_093000.zip", Path.GetFileName(updater.Status.Result!.Backup));
        Assert.Empty(updater.Status.Result.FontsAdded);
        Assert.Equal("mine", File.ReadAllText(Path.Combine(simHub.Path, "DashFonts", "DroidSans.ttf")));
        Assert.Equal("1.1.0", updater.Presence().Version?.ToString());
        Assert.Equal(
            ["System Monitor", "System Monitor_20261210_093000.zip"],
            Directory.EnumerateFileSystemEntries(Path.Combine(simHub.Path, "DashTemplates")).Select(Path.GetFileName).Order(StringComparer.Ordinal));
        Assert.Contains("is kept as System Monitor_20261210_093000.zip", DashboardNotice.Text(updater.Status));
    }

    [Fact]
    public async Task Install_PackageOfAnotherVersion_FailsAndKeepsTheInstalledOne()
    {
        using var simHub = SimHub("1.0.0");
        var package = Package("1.0.5");
        var (updater, _) = Create(simHub, GitHub(Release("v1.1.0", package), package));

        await updater.InstallAsync(UpdateChannel.Stable);

        Assert.Equal(UpdateStage.InstallFailed, updater.Status.Stage);
        Assert.Equal("1.0.0", updater.Presence().Version?.ToString());
        Assert.Single(Directory.EnumerateFileSystemEntries(Path.Combine(simHub.Path, "DashTemplates")));
    }

    [Fact]
    public void RemoveLeftovers_DeletesOnlyThisDashboardsUpdateFolders()
    {
        using var simHub = SimHub("1.0.0");
        var templates = Path.Combine(simHub.Path, "DashTemplates");
        Directory.CreateDirectory(Path.Combine(templates, "System Monitor.5.update-new"));
        Directory.CreateDirectory(Path.Combine(templates, "System Monitor.5.update-old"));
        Directory.CreateDirectory(Path.Combine(templates, "Trucker Information.5.update-old"));

        Assert.Equal(2, DashboardInstall.RemoveLeftovers(templates, Product));
        Assert.Equal(
            ["System Monitor", "Trucker Information.5.update-old"],
            Directory.EnumerateDirectories(templates).Select(Path.GetFileName).Order(StringComparer.Ordinal));
    }

    [Fact]
    public void IsCurrent_OfferForMissingDashboard_IsStaleOnceInstalled()
    {
        var status = new DashboardStatus(UpdateStage.Available, DashboardPresence.Missing, null, null, false, UpdateChannel.Stable, null);

        Assert.True(DashboardNotice.IsCurrent(status, DashboardPresence.Missing));
        Assert.False(DashboardNotice.IsCurrent(status, new DashboardPresence(DashboardPresenceKind.Installed, SemVer("1.0.0"))));
    }
}
