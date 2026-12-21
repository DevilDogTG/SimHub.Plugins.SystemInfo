using DevDogs.SystemInfo.Core.Processes;
using DevDogs.SystemInfo.Core.Updates;

namespace DevDogs.SystemInfo.Core;

/// <summary>
/// User settings, persisted by SimHub under the key <c>Settings</c>
/// (<c>PluginsData\Common\DDSystemInfoPlugin.Settings.json</c>). Initialisers are the defaults for a new install.
/// </summary>
public sealed class PluginSettings
{
    /// <summary>
    /// Process names to publish <c>Process.&lt;name&gt;.Running</c> for, separated by commas or new lines
    /// (see <see cref="ProcessNames.Parse"/>). A string rather than a list: SimHub's JSON loader appends to an
    /// initialised list, which would add the default again on every load.
    /// </summary>
    public string WatchedProcesses { get; set; } = ProcessNames.Default;

    /// <summary>Check GitHub for a newer plugin and dashboard the first time the page opens in a SimHub session (ADR-0004).</summary>
    public bool CheckForUpdates { get; set; } = true;

    /// <summary>Which releases the page offers, for the plugin and the System Monitor dashboard alike.</summary>
    public UpdateChannel UpdateChannel { get; set; } = UpdateChannel.Stable;

    /// <summary>Offer to install the System Monitor dashboard when it is missing; "Not now" turns it off.</summary>
    public bool SuggestSystemMonitor { get; set; } = true;

    /// <summary>Whether the System Monitor block shows its table of backups (docs/adr/ADR-0004, backups); hidden for a new install.</summary>
    public bool SystemMonitorBackupsShown { get; set; }

    /// <summary>Whether the WATCHED PROCESSES section of the settings page is unfolded.</summary>
    public bool ProcessesSectionExpanded { get; set; } = true;

    /// <summary>Whether the UPDATES section of the settings page is unfolded.</summary>
    public bool UpdatesSectionExpanded { get; set; } = true;
}
