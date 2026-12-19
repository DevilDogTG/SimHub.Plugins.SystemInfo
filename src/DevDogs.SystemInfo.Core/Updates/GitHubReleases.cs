using System;
using System.Collections.Generic;
using System.Linq;
using System.Security.Cryptography;
using System.Text.RegularExpressions;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace DevDogs.SystemInfo.Core.Updates;

/// <summary>
/// A file attached to a GitHub release.
/// </summary>
/// <param name="Name">The file name.</param>
/// <param name="DownloadUrl">Where to download it (on <c>https://github.com</c>).</param>
/// <param name="Size">The size in bytes.</param>
/// <param name="Sha256">The SHA-256 GitHub computed for it, as 64 lower-case hex digits, or <see langword="null"/> when none.</param>
public sealed record ReleaseAsset(
    string Name,
    Uri DownloadUrl,
    long Size,
    string? Sha256);

/// <summary>
/// A published release of the plugin or of the dashboard.
/// </summary>
/// <param name="Version">The version, from the tag.</param>
/// <param name="PageUrl">The release page (notes and downloads), or <see langword="null"/> when GitHub gave none.</param>
/// <param name="Package">The package file, or <see langword="null"/> when the release has none.</param>
/// <param name="IsPreRelease">Whether it is a pre-release: GitHub marks it as one or its version has a pre-release part.</param>
/// <param name="CannotInstallReason">Why it cannot be installed from the page, or <see langword="null"/> when it can.</param>
public sealed record ReleaseInfo(
    SemanticVersion Version,
    Uri? PageUrl,
    ReleaseAsset? Package,
    bool IsPreRelease,
    string? CannotInstallReason);

/// <summary>
/// A repository whose GitHub releases carry one package per version (docs/adr/ADR-0004).
/// </summary>
public sealed class ReleaseSource
{
    private readonly Func<SemanticVersion, string> _packageName;

    /// <summary>
    /// Initializes a new instance of the <see cref="ReleaseSource"/> class.
    /// </summary>
    /// <param name="repository">The repository, <c>owner/name</c>.</param>
    /// <param name="packageName">The package file's name for a version.</param>
    /// <param name="maxDownloadSize">The largest package the page downloads, in bytes.</param>
    public ReleaseSource(string repository, Func<SemanticVersion, string> packageName, long maxDownloadSize)
    {
        Repository = repository;
        _packageName = packageName;
        MaxDownloadSize = maxDownloadSize;
    }

    /// <summary>Gets the plugin's own releases: <c>DevDogs.SystemInfo-vX.Y.Z.zip</c>, at most 10 MB.</summary>
    public static ReleaseSource Plugin { get; } =
        new("DevilDogTG/SimHub.Plugins.SystemInfo", v => $"DevDogs.SystemInfo-v{v}.zip", 10 * 1024 * 1024);

    /// <summary>Gets the repository, <c>owner/name</c>.</summary>
    public string Repository { get; }

    /// <summary>Gets the largest package the page downloads, in bytes.</summary>
    public long MaxDownloadSize { get; }

    /// <summary>Gets the API address of the newest release that is not a draft or a pre-release.</summary>
    public Uri LatestReleaseUrl => new("https://api.github.com/repos/" + Repository + "/releases/latest");

    /// <summary>Gets the API address of the 30 newest releases, pre-releases included, newest first by creation.</summary>
    public Uri ReleasesUrl => new("https://api.github.com/repos/" + Repository + "/releases?per_page=30");

    /// <summary>
    /// The package file's name for a version.
    /// </summary>
    /// <param name="version">The version.</param>
    /// <returns>The file name.</returns>
    public string PackageName(SemanticVersion version) => _packageName(version);
}

/// <summary>
/// Reads releases from the GitHub API (docs/adr/ADR-0004).
/// </summary>
public static class GitHubReleases
{
    private static readonly Regex Digest = new("^sha256:(?<hex>[0-9a-fA-F]{64})$", RegexOptions.CultureInvariant);

    /// <summary>
    /// Reads the release of the Stable channel from the API's JSON.
    /// </summary>
    /// <param name="json">The body of <c>GET /repos/{owner}/{repo}/releases/latest</c>.</param>
    /// <param name="source">The repository and its package name.</param>
    /// <returns>
    /// The release, or <see langword="null"/> when it is a draft, its tag is not a version, or it is a pre-release
    /// (GitHub marks it as one or its tag has a pre-release part).
    /// </returns>
    /// <exception cref="UpdateException">The text is not a release.</exception>
    public static ReleaseInfo? Parse(string json, ReleaseSource source)
    {
        JObject release;
        try
        {
            release = JObject.Parse(json);
        }
        catch (JsonException ex)
        {
            throw new UpdateException("GitHub sent something that is not a release.", ex);
        }

        return Read(release, source) is { IsPreRelease: false } stable ? stable : null;
    }

    /// <summary>
    /// Reads the releases of the Pre-release channel from the API's JSON.
    /// </summary>
    /// <param name="json">The body of <c>GET /repos/{owner}/{repo}/releases</c>.</param>
    /// <param name="source">The repository and its package name.</param>
    /// <returns>The releases and pre-releases, in the order GitHub sent them, without drafts and tags that are not versions.</returns>
    /// <exception cref="UpdateException">The text is not a list of releases.</exception>
    public static IReadOnlyList<ReleaseInfo> ParseList(string json, ReleaseSource source)
    {
        JArray releases;
        try
        {
            releases = JArray.Parse(json);
        }
        catch (JsonException ex)
        {
            throw new UpdateException("GitHub sent something that is not a list of releases.", ex);
        }

        return releases.OfType<JObject>().Select(r => Read(r, source)).OfType<ReleaseInfo>().ToList();
    }

    /// <summary>
    /// The release with the highest version: what the Pre-release channel offers, pre-release or not.
    /// </summary>
    /// <param name="releases">The releases.</param>
    /// <returns>The release, or <see langword="null"/> when there is none.</returns>
    public static ReleaseInfo? Highest(IEnumerable<ReleaseInfo> releases) =>
        releases.Aggregate((ReleaseInfo?)null, (best, r) => best is null || r.Version.CompareTo(best.Version) > 0 ? r : best);

    /// <summary>
    /// Checks a download against the size and SHA-256 GitHub gave for it.
    /// </summary>
    /// <param name="content">The downloaded bytes.</param>
    /// <param name="asset">The asset.</param>
    /// <exception cref="UpdateException">The download does not match.</exception>
    public static void Verify(byte[] content, ReleaseAsset asset)
    {
        if (content.LongLength != asset.Size)
        {
            throw new UpdateException($"the download has {content.LongLength:N0} bytes, GitHub says {asset.Size:N0}");
        }

        using var sha = SHA256.Create();
        var hash = string.Concat(sha.ComputeHash(content).Select(b => b.ToString("x2", System.Globalization.CultureInfo.InvariantCulture)));
        if (!string.Equals(hash, asset.Sha256, StringComparison.Ordinal))
        {
            throw new UpdateException("the download does not match GitHub's checksum");
        }
    }

    /// <summary>Reads a release; <see langword="null"/> for a draft or a tag that is not a version.</summary>
    private static ReleaseInfo? Read(JObject release, ReleaseSource source)
    {
        if (release.Value<bool?>("draft") == true
            || !SemanticVersion.TryParse(release.Value<string>("tag_name"), out var parsed))
        {
            return null;
        }

        var version = parsed!;
        var packageName = source.PackageName(version);
        var package = (release["assets"] as JArray ?? [])
            .OfType<JObject>()
            .Where(a => string.Equals(a.Value<string>("name"), packageName, StringComparison.OrdinalIgnoreCase))
            .Select(ReadAsset)
            .FirstOrDefault(a => a is not null);

        var reason = package switch
        {
            null => $"the release has no {packageName}",
            { Sha256: null } => "GitHub gave no checksum for the download",
            { Size: var size } when size <= 0 || size > source.MaxDownloadSize => "GitHub gave an unexpected size for the download",
            _ => null,
        };

        return new ReleaseInfo(
            version,
            GitHubUrl(release.Value<string>("html_url")),
            package,
            release.Value<bool?>("prerelease") == true || version.IsPreRelease,
            reason);
    }

    /// <summary>Reads an asset; <see langword="null"/> when its download address is not on github.com.</summary>
    private static ReleaseAsset? ReadAsset(JObject asset)
    {
        var url = GitHubUrl(asset.Value<string>("browser_download_url"));
        if (url is null)
        {
            return null;
        }

        var digest = Digest.Match(asset.Value<string>("digest") ?? "");
        return new ReleaseAsset(
            asset.Value<string>("name")!,
            url,
            asset.Value<long?>("size") ?? -1,
            digest.Success ? digest.Groups["hex"].Value.ToLowerInvariant() : null);
    }

    /// <summary>An https address on github.com, or <see langword="null"/> for anything else.</summary>
    private static Uri? GitHubUrl(string? text) =>
        Uri.TryCreate(text, UriKind.Absolute, out var url)
        && url.Scheme == Uri.UriSchemeHttps
        && string.Equals(url.Host, "github.com", StringComparison.OrdinalIgnoreCase)
            ? url
            : null;
}
