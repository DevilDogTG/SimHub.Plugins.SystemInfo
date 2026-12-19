namespace DevDogs.SystemInfo.Core.Updates;

/// <summary>
/// The "Update channel" setting: which releases the plugin page offers, for the plugin and the dashboard alike
/// (docs/adr/ADR-0004).
/// </summary>
public enum UpdateChannel
{
    /// <summary>Releases only: GitHub's latest release, never a pre-release.</summary>
    Stable = 0,

    /// <summary>The highest version GitHub has, pre-release (dev build) or release.</summary>
    PreRelease = 1,
}
