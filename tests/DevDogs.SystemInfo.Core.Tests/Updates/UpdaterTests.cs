using System.Net;
using DevDogs.SystemInfo.Core.Updates;
using static DevDogs.SystemInfo.Core.Tests.Updates.UpdateTestData;

namespace DevDogs.SystemInfo.Core.Tests.Updates;

public class UpdaterTests
{
    private const string LatestUrl = "https://api.github.com/repos/DevilDogTG/SimHub.Plugins.SystemInfo/releases/latest";
    private const string ReleasesUrl = "https://api.github.com/repos/DevilDogTG/SimHub.Plugins.SystemInfo/releases?per_page=30";

    private static (Updater Updater, FakeHttp Http) Create(TempFolder folder, string installed, Func<HttpRequestMessage, HttpResponseMessage> answer)
    {
        var http = new FakeHttp(answer);
        return (new Updater(new HttpClient(http), ReleaseSource.Plugin, SemVer(installed), folder.Path, () => 99), http);
    }

    /// <summary>Answers the API with <paramref name="json"/> and the download with <paramref name="zip"/>.</summary>
    private static Func<HttpRequestMessage, HttpResponseMessage> GitHub(string json, byte[] zip) =>
        r => r.RequestUri!.Host == "api.github.com" ? FakeHttp.Json(json) : FakeHttp.Bytes(zip);

    [Fact]
    public async Task CheckAsync_NewerRelease_IsAvailable()
    {
        using var folder = PluginFolder();
        var (updater, http) = Create(folder, "1.0.0", _ => FakeHttp.Json(PluginRelease("v1.1.0")));

        await updater.CheckAsync(UpdateChannel.Stable, manual: false);

        Assert.Equal(UpdateStage.Available, updater.Status.Stage);
        Assert.Equal("1.1.0", updater.Status.Release!.Version.ToString());
        Assert.False(updater.Status.IsBreaking);
        var request = Assert.Single(http.Requests);
        Assert.Equal(LatestUrl, request.RequestUri!.ToString());
        Assert.Equal("DevDogs.SystemInfo/1.0.0", request.Headers.UserAgent.ToString());
    }

    [Fact]
    public async Task CheckAsync_NewMajor_IsBreaking()
    {
        using var folder = PluginFolder();
        var (updater, _) = Create(folder, "1.0.0", _ => FakeHttp.Json(PluginRelease("v2.0.0")));

        await updater.CheckAsync(UpdateChannel.Stable, manual: false);

        Assert.True(updater.Status.IsBreaking);
        Assert.Contains("renames or removes properties", UpdateNotice.Text(updater.Status));
    }

    [Theory]
    [InlineData("1.1.0", "v1.1.0")]
    [InlineData("1.2.0-dev.1", "v1.1.0")]
    public async Task CheckAsync_NothingNewer_IsUpToDate(string installed, string latest)
    {
        using var folder = PluginFolder();
        var (updater, _) = Create(folder, installed, _ => FakeHttp.Json(PluginRelease(latest)));

        await updater.CheckAsync(UpdateChannel.Stable, manual: true);

        Assert.Equal(UpdateStage.UpToDate, updater.Status.Stage);
        Assert.Null(updater.Status.Release);
    }

    [Fact]
    public async Task CheckAsync_NoReleaseYet_IsUpToDate()
    {
        using var folder = PluginFolder();
        var (updater, _) = Create(folder, "1.0.0", _ => FakeHttp.Status(HttpStatusCode.NotFound));

        await updater.CheckAsync(UpdateChannel.Stable, manual: true);

        Assert.Equal(UpdateStage.UpToDate, updater.Status.Stage);
    }

    [Fact]
    public async Task CheckAsync_RateLimited_FailsWithAMessage()
    {
        using var folder = PluginFolder();
        var (updater, _) = Create(folder, "1.0.0", _ => FakeHttp.Status(HttpStatusCode.Forbidden));

        await updater.CheckAsync(UpdateChannel.Stable, manual: true);

        Assert.Equal(UpdateStage.CheckFailed, updater.Status.Stage);
        Assert.StartsWith("Could not check for updates: GitHub refused the request", UpdateNotice.Text(updater.Status));
    }

    [Fact]
    public async Task CheckAsync_NoNetwork_FailsInsteadOfStayingChecking()
    {
        using var folder = PluginFolder();
        var (updater, _) = Create(folder, "1.0.0", _ => throw new HttpRequestException("No such host is known."));

        await updater.CheckAsync(UpdateChannel.Stable, manual: true);

        Assert.Equal(UpdateStage.CheckFailed, updater.Status.Stage);
        Assert.Equal("could not reach GitHub (No such host is known.)", updater.Status.Error);
    }

    [Fact]
    public async Task CheckAsync_PreRelease_ReadsTheListAndOffersTheHighest()
    {
        using var folder = PluginFolder();
        var list = ReleasesJson(PluginRelease("v1.1.0"), PluginRelease("v1.2.0-dev.1", prerelease: true));
        var (updater, http) = Create(folder, "1.1.0", _ => FakeHttp.Json(list));

        await updater.CheckAsync(UpdateChannel.PreRelease, manual: false);

        Assert.Equal(ReleasesUrl, Assert.Single(http.Requests).RequestUri!.ToString());
        Assert.Equal("Pre-release 1.2.0-dev.1 is available.", UpdateNotice.Text(updater.Status));
    }

    [Fact]
    public async Task InstallAsync_VerifiedZip_ReplacesTheFiles()
    {
        using var folder = PluginFolder();
        var zip = PluginZip();
        var (updater, _) = Create(folder, "1.0.0", GitHub(ReleaseJson(ReleaseSource.Plugin, "v1.1.0", zip), zip));
        await updater.CheckAsync(UpdateChannel.Stable, manual: false);

        await updater.InstallAsync();

        Assert.Equal(UpdateStage.Installed, updater.Status.Stage);
        Assert.Equal("new " + UpdatePackage.PluginDll, folder.Read(UpdatePackage.PluginDll));
        Assert.Equal("Version 1.1.0 is installed. Restart SimHub to start using it.", UpdateNotice.Text(updater.Status));

        // Once installed, a new check does nothing until SimHub restarts.
        await updater.CheckAsync(UpdateChannel.Stable, manual: true);
        Assert.Equal(UpdateStage.Installed, updater.Status.Stage);
    }

    [Fact]
    public async Task InstallAsync_DownloadDoesNotMatchTheChecksum_FailsAndLeavesTheFiles()
    {
        using var folder = PluginFolder();
        var zip = PluginZip();
        var tampered = Zip(UpdatePackage.PluginDll, UpdatePackage.CoreDll, "DevDogs.SystemInfo.INSTALL.txt");
        var (updater, _) = Create(folder, "1.0.0", GitHub(ReleaseJson(ReleaseSource.Plugin, "v1.1.0", zip), tampered));
        await updater.CheckAsync(UpdateChannel.Stable, manual: false);

        await updater.InstallAsync();

        Assert.Equal(UpdateStage.InstallFailed, updater.Status.Stage);
        Assert.Equal("old " + UpdatePackage.PluginDll, folder.Read(UpdatePackage.PluginDll));
        Assert.Equal(2, folder.Names().Count);
    }

    [Fact]
    public async Task InstallAsync_ReleaseWithoutPackage_DoesNothing()
    {
        using var folder = PluginFolder();
        var (updater, http) = Create(folder, "1.0.0",
            _ => FakeHttp.Json(ReleaseJson(ReleaseSource.Plugin, "v1.1.0", PluginZip(), assetName: "something-else.zip")));
        await updater.CheckAsync(UpdateChannel.Stable, manual: false);

        await updater.InstallAsync();

        Assert.Equal(UpdateStage.Available, updater.Status.Stage);
        Assert.Single(http.Requests);
        Assert.Contains("download it from the release page", UpdateNotice.Text(updater.Status));
    }
}
