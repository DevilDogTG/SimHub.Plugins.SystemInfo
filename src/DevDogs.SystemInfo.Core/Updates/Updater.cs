using System;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;

namespace DevDogs.SystemInfo.Core.Updates;

/// <summary>
/// Where an update (of the plugin or of the dashboard) stands.
/// </summary>
public enum UpdateStage
{
    /// <summary>Not checked yet in this SimHub session.</summary>
    Idle,

    /// <summary>Asking GitHub for the newest release.</summary>
    Checking,

    /// <summary>No newer release.</summary>
    UpToDate,

    /// <summary>The check failed.</summary>
    CheckFailed,

    /// <summary>A newer release exists.</summary>
    Available,

    /// <summary>Downloading and installing the newer release.</summary>
    Installing,

    /// <summary>The newer release is installed.</summary>
    Installed,

    /// <summary>The install failed; the files are as they were.</summary>
    InstallFailed,
}

/// <summary>
/// A snapshot of the plugin's update.
/// </summary>
/// <param name="Stage">Where it stands.</param>
/// <param name="Installed">The running version.</param>
/// <param name="Release">The newest release, once a check found one that is newer.</param>
/// <param name="Error">What went wrong, for <see cref="UpdateStage.CheckFailed"/> and <see cref="UpdateStage.InstallFailed"/>.</param>
/// <param name="Manual">Whether the user asked for the last check (failures and "up to date" are only shown then).</param>
/// <param name="Channel">The channel of the last check.</param>
public sealed record UpdateStatus(
    UpdateStage Stage,
    SemanticVersion Installed,
    ReleaseInfo? Release,
    string? Error,
    bool Manual,
    UpdateChannel Channel = UpdateChannel.Stable)
{
    /// <summary>Gets a value indicating whether the newer release is a new major version (renamed or removed properties).</summary>
    public bool IsBreaking => Release is not null && Release.Version.Major > Installed.Major;

    /// <summary>Gets why the newer release cannot be installed from the page, or <see langword="null"/> when it can.</summary>
    public string? CannotInstallReason => Release?.CannotInstallReason;
}

/// <summary>
/// Checks GitHub for a newer release of the plugin and installs it on request (docs/adr/ADR-0004). One instance serves
/// the whole SimHub session: the plugin instance a game switch creates must see the same state.
/// </summary>
public sealed class Updater
{
    private readonly ReleaseClient _client;
    private readonly ReleaseSource _source;
    private readonly string _pluginFolder;
    private readonly Func<long> _stamp;
    private readonly object _lock = new();
    private UpdateStatus _status;

    /// <summary>
    /// Initializes a new instance of the <see cref="Updater"/> class.
    /// </summary>
    /// <param name="http">The HTTP client; it must follow redirects.</param>
    /// <param name="source">Where the releases are.</param>
    /// <param name="installed">The running version.</param>
    /// <param name="pluginFolder">The folder that holds the plugin DLL (SimHub's folder).</param>
    /// <param name="stamp">Makes each install's temporary file names unique; the time in ticks when <see langword="null"/>.</param>
    public Updater(HttpClient http, ReleaseSource source, SemanticVersion installed, string pluginFolder, Func<long>? stamp = null)
    {
        _client = new ReleaseClient(http, installed);
        _source = source;
        _pluginFolder = pluginFolder;
        _stamp = stamp ?? (() => DateTime.UtcNow.Ticks);
        _status = new UpdateStatus(UpdateStage.Idle, installed, null, null, false);
    }

    /// <summary>
    /// Raised after <see cref="Status"/> changes, on any thread.
    /// </summary>
    public event EventHandler? StatusChanged;

    /// <summary>
    /// Gets where the update stands.
    /// </summary>
    public UpdateStatus Status
    {
        get
        {
            lock (_lock)
            {
                return _status;
            }
        }
    }

    /// <summary>
    /// Creates the updater the plugin uses: releases of <see cref="ReleaseSource.Plugin"/>, with its own HTTP client.
    /// </summary>
    /// <param name="installed">The running version.</param>
    /// <param name="pluginFolder">The folder that holds the plugin DLL (SimHub's folder).</param>
    /// <returns>The updater.</returns>
    public static Updater ForGitHub(SemanticVersion installed, string pluginFolder) =>
        new(new HttpClient { Timeout = TimeSpan.FromSeconds(60) }, ReleaseSource.Plugin, installed, pluginFolder);

    /// <summary>
    /// Asks GitHub for the newest release of a channel. Does nothing while a check or an install runs, or once an install
    /// is done. Only a version above the running one is offered, on either channel.
    /// </summary>
    /// <param name="channel">Which releases to consider.</param>
    /// <param name="manual">Whether the user asked for it.</param>
    /// <param name="cancellationToken">Cancels the request.</param>
    /// <returns>A task that completes when the check is done.</returns>
    public async Task CheckAsync(UpdateChannel channel, bool manual, CancellationToken cancellationToken = default)
    {
        if (!TryMove(s => s.Stage is not (UpdateStage.Checking or UpdateStage.Installing or UpdateStage.Installed),
                s => s with { Stage = UpdateStage.Checking, Error = null, Manual = manual, Channel = channel }))
        {
            return;
        }

        try
        {
            var release = await _client.NewestAsync(_source, channel, cancellationToken).ConfigureAwait(false);
            Set(s => release is not null && release.Version.CompareTo(s.Installed) > 0
                ? s with { Stage = UpdateStage.Available, Release = release }
                : s with { Stage = UpdateStage.UpToDate, Release = null });
        }
        catch (Exception ex)
        {
            // Any failure ends the check: a stage left at Checking would keep the page's buttons off for the session.
            Set(s => s with { Stage = UpdateStage.CheckFailed, Error = ReleaseClient.Describe(ex) });
        }
    }

    /// <summary>
    /// Downloads the newer release, checks it and puts its files in place. Only from <see cref="UpdateStage.Available"/>
    /// or <see cref="UpdateStage.InstallFailed"/> with a release that can be installed.
    /// </summary>
    /// <param name="cancellationToken">Cancels the download.</param>
    /// <returns>A task that completes when the install is done or has failed.</returns>
    public async Task InstallAsync(CancellationToken cancellationToken = default)
    {
        ReleaseInfo? release = null;
        if (!TryMove(s => s.Stage is (UpdateStage.Available or UpdateStage.InstallFailed) && s.Release is not null && s.CannotInstallReason is null,
                s =>
                {
                    release = s.Release;
                    return s with { Stage = UpdateStage.Installing, Error = null };
                }))
        {
            return;
        }

        try
        {
            var zip = await _client.DownloadAsync(release!, _source.MaxDownloadSize, cancellationToken).ConfigureAwait(false);
            var files = UpdatePackage.Read(zip);
            PluginFileSwap.Install(_pluginFolder, files, _stamp());
            Set(s => s with { Stage = UpdateStage.Installed });
        }
        catch (Exception ex)
        {
            // Any failure ends the install; PluginFileSwap has already put the folder back.
            Set(s => s with { Stage = UpdateStage.InstallFailed, Error = ReleaseClient.Describe(ex) });
        }
    }

    /// <summary>Changes the status when <paramref name="allowed"/> holds, then raises <see cref="StatusChanged"/>.</summary>
    private bool TryMove(Func<UpdateStatus, bool> allowed, Func<UpdateStatus, UpdateStatus> next)
    {
        lock (_lock)
        {
            if (!allowed(_status))
            {
                return false;
            }

            _status = next(_status);
        }

        StatusChanged?.Invoke(this, EventArgs.Empty);
        return true;
    }

    private void Set(Func<UpdateStatus, UpdateStatus> next) => TryMove(_ => true, next);
}
