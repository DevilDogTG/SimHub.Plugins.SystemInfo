using System;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Threading;
using System.Threading.Tasks;

namespace DevDogs.SystemInfo.Core.Updates;

/// <summary>
/// An update that cannot be checked or installed; the message is shown on the plugin page.
/// </summary>
public sealed class UpdateException : Exception
{
    /// <summary>Initializes a new instance of the <see cref="UpdateException"/> class.</summary>
    /// <param name="message">What went wrong, for the user.</param>
    public UpdateException(string message)
        : base(message)
    {
    }

    /// <summary>Initializes a new instance of the <see cref="UpdateException"/> class.</summary>
    /// <param name="message">What went wrong, for the user.</param>
    /// <param name="inner">The cause.</param>
    public UpdateException(string message, Exception inner)
        : base(message, inner)
    {
    }
}

/// <summary>
/// Asks the GitHub API for a repository's releases and downloads their packages (docs/adr/ADR-0004). Shared by the
/// plugin's own updater and the dashboard's.
/// </summary>
public sealed class ReleaseClient
{
    private readonly HttpClient _http;
    private readonly ProductInfoHeaderValue _userAgent;

    /// <summary>
    /// Initializes a new instance of the <see cref="ReleaseClient"/> class.
    /// </summary>
    /// <param name="http">The HTTP client; it must follow redirects (GitHub's downloads redirect to its file storage).</param>
    /// <param name="installed">The plugin's version, for the user agent GitHub requires.</param>
    public ReleaseClient(HttpClient http, SemanticVersion installed)
    {
        _http = http;
        _userAgent = new ProductInfoHeaderValue("DevDogs.SystemInfo", installed.ToString());
    }

    /// <summary>
    /// The release a channel offers: on Stable GitHub's latest release that is not a pre-release, on Pre-release the
    /// highest version of the newest releases.
    /// </summary>
    /// <param name="source">The repository.</param>
    /// <param name="channel">Which releases to consider.</param>
    /// <param name="cancellationToken">Cancels the request.</param>
    /// <returns>The release, or <see langword="null"/> when there is none.</returns>
    public async Task<ReleaseInfo?> NewestAsync(ReleaseSource source, UpdateChannel channel, CancellationToken cancellationToken)
    {
        if (channel == UpdateChannel.PreRelease)
        {
            var list = await GetJsonAsync(source.ReleasesUrl, cancellationToken).ConfigureAwait(false);
            return list is null ? null : GitHubReleases.Highest(GitHubReleases.ParseList(list, source));
        }

        var latest = await GetJsonAsync(source.LatestReleaseUrl, cancellationToken).ConfigureAwait(false);
        return latest is null ? null : GitHubReleases.Parse(latest, source);
    }

    /// <summary>
    /// Downloads a release's package and checks it against GitHub's size and checksum.
    /// </summary>
    /// <param name="release">The release; it must be installable (<see cref="ReleaseInfo.CannotInstallReason"/> is <see langword="null"/>).</param>
    /// <param name="maxSize">The largest download accepted, in bytes.</param>
    /// <param name="cancellationToken">Cancels the download.</param>
    /// <returns>The package's bytes.</returns>
    /// <exception cref="UpdateException">The release cannot be installed, or the download failed or does not match.</exception>
    public async Task<byte[]> DownloadAsync(ReleaseInfo release, long maxSize, CancellationToken cancellationToken)
    {
        if (release.CannotInstallReason is not null || release.Package is null)
        {
            throw new UpdateException(release.CannotInstallReason ?? "the release has no package");
        }

        var asset = release.Package;
        using var request = Request(asset.DownloadUrl, "application/octet-stream");
        using var response = await _http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancellationToken).ConfigureAwait(false);
        if (!response.IsSuccessStatusCode)
        {
            throw new UpdateException($"the download failed: {(int)response.StatusCode} {response.ReasonPhrase}");
        }

        using var stream = await response.Content.ReadAsStreamAsync().ConfigureAwait(false);
        using var content = new MemoryStream();
        var buffer = new byte[81920];
        int read;
        while ((read = await stream.ReadAsync(buffer, 0, buffer.Length, cancellationToken).ConfigureAwait(false)) > 0)
        {
            if (content.Length + read > maxSize)
            {
                throw new UpdateException("the download is larger than expected");
            }

            content.Write(buffer, 0, read);
        }

        var bytes = content.ToArray();
        GitHubReleases.Verify(bytes, asset);
        return bytes;
    }

    /// <summary>
    /// What a failure says on the page.
    /// </summary>
    /// <param name="ex">The failure.</param>
    /// <returns>The text, for the user.</returns>
    public static string Describe(Exception ex) => ex switch
    {
        UpdateException => ex.Message,
        TaskCanceledException => "GitHub did not answer in time",
        HttpRequestException => "could not reach GitHub (" + (ex.InnerException?.Message ?? ex.Message) + ")",
        IOException or UnauthorizedAccessException => ex.Message,
        _ => $"{ex.GetType().Name}: {ex.Message}",
    };

    /// <summary>Gets an API answer; <see langword="null"/> for 404 (no published release yet).</summary>
    private async Task<string?> GetJsonAsync(Uri url, CancellationToken cancellationToken)
    {
        using var request = Request(url, "application/vnd.github+json");
        request.Headers.Add("X-GitHub-Api-Version", "2022-11-28");
        using var response = await _http.SendAsync(request, cancellationToken).ConfigureAwait(false);
        if (response.StatusCode == HttpStatusCode.NotFound)
        {
            return null;
        }

        if (response.StatusCode is HttpStatusCode.Forbidden or (HttpStatusCode)429)
        {
            throw new UpdateException("GitHub refused the request (too many checks from this network); try again later");
        }

        if (!response.IsSuccessStatusCode)
        {
            throw new UpdateException($"GitHub answered {(int)response.StatusCode} {response.ReasonPhrase}");
        }

        return await response.Content.ReadAsStringAsync().ConfigureAwait(false);
    }

    private HttpRequestMessage Request(Uri url, string accept)
    {
        var request = new HttpRequestMessage(HttpMethod.Get, url);
        request.Headers.UserAgent.Add(_userAgent);
        request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue(accept));
        return request;
    }
}
