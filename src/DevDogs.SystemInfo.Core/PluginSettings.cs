using DevDogs.SystemInfo.Processes;

namespace DevDogs.SystemInfo;

/// <summary>
/// User settings, persisted by SimHub under the key <c>DDSystemInfoPluginSettings</c>
/// (<c>PluginsData\Common\DDSystemInfoPluginSettings.json</c>). Initialisers are the defaults for a new install.
/// </summary>
public sealed class PluginSettings
{
    /// <summary>
    /// Process names to publish <c>Process.&lt;name&gt;.Running</c> for, separated by commas or new lines
    /// (see <see cref="ProcessNames.Parse"/>). A string rather than a list: SimHub's JSON loader appends to an
    /// initialised list, which would add the default again on every load.
    /// </summary>
    public string WatchedProcesses { get; set; } = ProcessNames.Default;
}
