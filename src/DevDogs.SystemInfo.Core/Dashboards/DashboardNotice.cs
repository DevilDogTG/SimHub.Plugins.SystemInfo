using System.IO;
using DevDogs.SystemInfo.Core.Updates;

namespace DevDogs.SystemInfo.Core.Dashboards;

/// <summary>
/// What the plugin page says about a dashboard's check or install (docs/adr/ADR-0004), in the dashboard's block.
/// </summary>
public static class DashboardNotice
{
    /// <summary>
    /// The notice for a status, or <see langword="null"/> when there is nothing to say. A check the page started by itself
    /// says nothing unless it found a release; one the user asked for also reports "up to date" and failures.
    /// </summary>
    /// <param name="status">The status.</param>
    /// <returns>The text.</returns>
    public static string? Text(DashboardStatus status)
    {
        if (status.Restored is { } restored)
        {
            return RestoreText(status, restored);
        }

        var name = status.Release is { } release ? UpdateNotice.Name(release) : "the dashboard";
        return status.Stage switch
        {
            UpdateStage.Checking when status.Manual => "Checking for dashboard updates...",
            UpdateStage.UpToDate when status.Manual => status.Presence switch
            {
                { Kind: DashboardPresenceKind.Linked } => null, // the presence line already says why
                { Kind: DashboardPresenceKind.Installed, Version: { } version } => $"You have the latest version ({version}).",
                _ => "No release of the dashboard is published yet.",
            },
            UpdateStage.CheckFailed when status.Manual => $"Could not check for dashboard updates: {UpdateNotice.Sentence(status.Error)}",
            UpdateStage.Available when status.IsFirstInstall => $"{UpdateNotice.Capitalised(name)} can be installed."
                + CannotInstall(status),
            UpdateStage.Available => $"{UpdateNotice.Capitalised(name)} is available."
                + (status.Presence.Version is null ? " The installed copy does not say which version it is." : "")
                + CannotInstall(status),
            UpdateStage.Installing => $"Installing {name}...",
            UpdateStage.Installed => $"{UpdateNotice.Capitalised(name)} is installed, and SimHub shows it already."
                + (status.Result?.Backup is { } backup ? $" The copy you had is kept as {Path.GetFileName(backup)} in SimHub's DashTemplates folder." : "")
                + (status.Result?.FontsAdded.Count > 0 ? " Restart SimHub to load the fonts it added." : "")
                + (status.Result?.FontsError is { } fonts ? $" Some of its fonts could not be added ({fonts.TrimEnd('.')})." : ""),
            UpdateStage.InstallFailed => $"Could not install {name}: {UpdateNotice.Sentence(status.Error)}",
            _ => null,
        };
    }

    /// <summary>
    /// Whether a check's result still fits the dashboard as it is now: the user may have installed, removed or edited it
    /// since (a release offered for a missing dashboard is stale once it is there, "up to date" once its version changed).
    /// </summary>
    /// <param name="status">The status.</param>
    /// <param name="presence">The dashboard now.</param>
    /// <returns><see langword="true"/> when the notice may be shown.</returns>
    public static bool IsCurrent(DashboardStatus status, DashboardPresence presence) => status.Stage switch
    {
        UpdateStage.Available when status.IsFirstInstall => presence.Kind == DashboardPresenceKind.Missing,
        UpdateStage.Available => presence.Kind == DashboardPresenceKind.Installed
            && (presence.Version is null || status.Release is null || status.Release.Version.CompareTo(presence.Version) > 0),
        UpdateStage.UpToDate => presence.Kind == status.Presence.Kind
            && presence.Version?.ToString() == status.Presence.Version?.ToString(),
        _ => true,
    };

    /// <summary>Whether SimHub has to restart to load what the install added (its fonts).</summary>
    /// <param name="status">The status.</param>
    /// <returns><see langword="true"/> when a restart is needed.</returns>
    public static bool NeedsRestart(DashboardStatus status) =>
        status.Stage == UpdateStage.Installed && status.Result?.FontsAdded.Count > 0;

    /// <summary>
    /// The notice of a restore (docs/adr/ADR-0004, backups): shown only in the dashboard's block, where the user clicked
    /// Restore, never on the bar.
    /// </summary>
    private static string? RestoreText(DashboardStatus status, DashboardBackup restored)
    {
        var held = restored.Version is { } version
            ? (version.IsPreRelease ? "pre-release " : "version ") + version
            : "the dashboard";
        var from = "the backup of " + DashboardBackups.When(restored.Time);
        return status.Stage switch
        {
            UpdateStage.Installing => $"Restoring {held} from {from}...",
            UpdateStage.Installed => $"{UpdateNotice.Capitalised(held)} is restored from {from}, and SimHub shows it already."
                + (status.Result?.Backup is not null ? " The one you had is kept as a backup." : "")
                + (status.Result?.FontsAdded.Count > 0 ? " Restart SimHub to load the fonts it added." : "")
                + (status.Result?.FontsError is { } fonts ? $" Some of its fonts could not be added ({fonts.TrimEnd('.')})." : ""),
            UpdateStage.InstallFailed => $"Could not restore {from}: {UpdateNotice.Sentence(status.Error)}",
            _ => null,
        };
    }

    private static string CannotInstall(DashboardStatus status) =>
        status.Release?.CannotInstallReason is { } reason
            ? $" It cannot be installed from here ({reason}): download it from the release page."
            : "";
}
