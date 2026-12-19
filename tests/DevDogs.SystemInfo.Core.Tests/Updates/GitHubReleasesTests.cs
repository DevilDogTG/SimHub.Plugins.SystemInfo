using DevDogs.SystemInfo.Core.Updates;
using static DevDogs.SystemInfo.Core.Tests.Updates.UpdateTestData;

namespace DevDogs.SystemInfo.Core.Tests.Updates;

public class GitHubReleasesTests
{
    private static readonly ReleaseSource Plugin = ReleaseSource.Plugin;

    [Fact]
    public void PluginSource_NamesThePackageAsTheFirstRelease()
    {
        Assert.Equal("DevDogs.SystemInfo-v1.0.0.zip", Plugin.PackageName(SemVer("1.0.0")));
        Assert.Equal("https://api.github.com/repos/DevilDogTG/SimHub.Plugins.SystemInfo/releases/latest", Plugin.LatestReleaseUrl.ToString());
    }

    [Fact]
    public void Parse_Release_ReadsVersionPageAndPackage()
    {
        var zip = PluginZip();
        var release = GitHubReleases.Parse(ReleaseJson(Plugin, "v1.1.0", zip), Plugin)!;

        Assert.Equal("1.1.0", release.Version.ToString());
        Assert.False(release.IsPreRelease);
        Assert.Null(release.CannotInstallReason);
        Assert.Equal("https://github.com/DevilDogTG/SimHub.Plugins.SystemInfo/releases/tag/v1.1.0", release.PageUrl!.ToString());
        Assert.Equal(zip.Length, release.Package!.Size);
        Assert.Equal(Sha256(zip), release.Package.Sha256);
    }

    [Theory]
    [InlineData(true, false, "v1.1.0")]
    [InlineData(false, true, "v1.1.0")]
    [InlineData(false, false, "v1.1.0-dev.1")]
    [InlineData(false, false, "nightly")]
    public void Parse_DraftsPreReleasesAndNonVersions_AreNotStable(bool draft, bool prerelease, string tag)
    {
        var json = ReleaseJson(Plugin, tag.StartsWith('v') ? tag : "v1.0.0", PluginZip(), draft: draft, prerelease: prerelease)
            .Replace("\"tag_name\": \"v1.0.0\"", $"\"tag_name\": \"{tag}\"");

        Assert.Null(GitHubReleases.Parse(json, Plugin));
    }

    [Fact]
    public void Parse_NotJson_Throws() =>
        Assert.Throws<UpdateException>(() => GitHubReleases.Parse("<html>", Plugin));

    [Fact]
    public void Parse_NoPackage_SaysWhy()
    {
        var release = GitHubReleases.Parse(ReleaseJson(Plugin, "v1.1.0", PluginZip(), assetName: "other.zip"), Plugin)!;

        Assert.Equal("the release has no DevDogs.SystemInfo-v1.1.0.zip", release.CannotInstallReason);
    }

    [Fact]
    public void Parse_NoDigest_SaysWhy()
    {
        var release = GitHubReleases.Parse(ReleaseJson(Plugin, "v1.1.0", PluginZip(), digest: null), Plugin)!;

        Assert.Equal("GitHub gave no checksum for the download", release.CannotInstallReason);
    }

    [Fact]
    public void Parse_DownloadOffGitHub_IsIgnored()
    {
        var release = GitHubReleases.Parse(ReleaseJson(Plugin, "v1.1.0", PluginZip(), downloadHost: "example.com"), Plugin)!;

        Assert.Null(release.Package);
        Assert.NotNull(release.CannotInstallReason);
    }

    [Fact]
    public void ParseList_Highest_TakesTheHighestVersionPreReleaseOrNot()
    {
        var json = ReleasesJson(
            PluginRelease("v1.2.0-dev.1", prerelease: true),
            PluginRelease("v1.1.1"),
            ReleaseJson(Plugin, "v9.0.0", PluginZip(), draft: true));

        var highest = GitHubReleases.Highest(GitHubReleases.ParseList(json, Plugin))!;

        Assert.Equal("1.2.0-dev.1", highest.Version.ToString());
        Assert.True(highest.IsPreRelease);
    }

    [Fact]
    public void Verify_WrongSizeOrHash_Throws()
    {
        var zip = PluginZip();
        var asset = new ReleaseAsset("x.zip", new Uri("https://github.com/x"), zip.Length, Sha256(zip));

        GitHubReleases.Verify(zip, asset);
        Assert.Throws<UpdateException>(() => GitHubReleases.Verify(zip, asset with { Size = zip.Length + 1 }));
        Assert.Throws<UpdateException>(() => GitHubReleases.Verify(zip, asset with { Sha256 = new string('0', 64) }));
    }
}
