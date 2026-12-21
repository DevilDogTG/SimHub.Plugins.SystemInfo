# ADR-0004: Update the plugin and install the System Monitor dashboard from GitHub releases

- Status: accepted
- Date: 2026-12-10

## Context
Users install the plugin by closing SimHub and extracting the release zip into the SimHub folder, and the System
Monitor dashboard (`DevilDogTG/SimHub.Dashboard.SystemMonitor`, which binds only to this plugin) by importing a
`.simhubdash`. Most users never find out that a newer version exists. The owner asked the plugin page to update the
plugin and to offer to install and update the dashboard.

The DevDogs TruckSimulator plugin already does both. Its ADR-0009 covers self-update: rename the loaded DLLs, write the
new ones, then restart through `PluginManager.RequestApplicationExit(true)`. Its ADR-0013 covers installing a dashboard
into `DashTemplates`: a backup zip, a write-time touch so SimHub reloads it, and fonts copied to `DashFonts`. Since its
ADR-0011 it reads `channel.json` files in a packages repository. This plugin is not part of that family.

## Options Considered
- **A: a packages repository with `channel.json` files** (TruckSimulator ADR-0011). It avoids the GitHub API rate
  limit, but adds a repository and a second step to every release.
- **B: each repository's own GitHub releases**, through the GitHub API (TruckSimulator ADR-0009 before ADR-0011).
  Releases already happen there, so nothing changes in the release process. Unsigned requests are limited to 60 an
  hour per IP address, and a page-open check uses at most two.
- **C: install silently at start.** Rejected: a new major version renames properties and would break dashboards
  without the user knowing.

## Decision
Option B, installed on the user's click. The owner chose it on 2026-12-10. The code is ported from TruckSimulator (Core
`Updates/` and `Dashboards/`, tested; the page is the UPDATES section of `UI/SettingsControl`, code in
`UI/SettingsControl.Updates.cs`).

- **When it checks:** the first time the page opens in a SimHub session (setting `CheckForUpdates`, on by default,
  because the check sends the user's IP address to GitHub) and on **Check now**. Only the page shows the result.
- **Channels** (setting `UpdateChannel`, shared by the plugin and the dashboard):
  - Stable reads `releases/latest` and ignores a release that is a pre-release, whether GitHub marks it or its tag
    has a pre-release part.
  - Pre-release reads `releases?per_page=30` and takes the highest version, released or not.
  - Only a version above the installed one is offered. Changing the channel after a check checks again.
- **Plugin package:** the asset `DevDogs.SystemInfo-vX.Y.Z.zip` on the release `vX.Y.Z` of
  `DevilDogTG/SimHub.Plugins.SystemInfo`. It is at most 10 MB, has a `sha256:` digest that the download must match,
  and is downloaded from `github.com` only.
  - Every entry must sit at the root and be one of `DevDogs.SystemInfo.dll`, `DevDogs.SystemInfo.Core.dll`,
    `DevDogs.SystemInfo.INSTALL.txt` or `DevDogs.SystemInfo.LICENSE.txt`. Both DLLs must be there.
  - `build/New-ReleasePackage.ps1` writes this zip.
  - The swap follows TruckSimulator ADR-0009: `<name>.<stamp>.update-new`, then the current file is renamed to
    `.update-old`, with rollback on failure. Leftovers are deleted at the next `Init`. The page then offers
    **Restart SimHub**.
  - A new major version shows a warning that properties may have been renamed.
- **Dashboard package:** the asset `System.Monitor.vX.Y.Z.simhubdash` on the release `vX.Y.Z` of
  `DevilDogTG/SimHub.Dashboard.SystemMonitor`. It is at most 20 MB and must match GitHub's digest.
  - Entries must all be under `System Monitor/` (what `git archive <commit>:src` writes), with plain relative paths.
  - The package must include `System Monitor.djson` and `System Monitor.djson.metadata`, and the metadata's
    `DashboardVersion` must equal the release's version.
  - It is installed as in TruckSimulator ADR-0013:
    1. The files are staged in `<name>.<stamp>.update-new`.
    2. An installed folder is zipped as `System Monitor_<yyyyMMdd_HHmmss>.zip` in `DashTemplates`, then moved aside.
    3. The new folder is moved in, with rollback if that fails.
    4. Every file's write time is set, so SimHub shows the new dashboard without a restart.
    5. Fonts missing from `DashFonts` are added. A restart is asked for only when one was added.
  - A folder that is a junction or a symbolic link (the maintainer's link to the repository) is never written to or
    checked.
- **Dashboard offer:** a missing dashboard gets "Install" and "Not now". "Not now" turns `SuggestSystemMonitor` off,
  which hides the offer from automatic checks. **Check now** still shows it.
- **One updater of each kind per AppDomain**, so a plugin instance re-created by a game switch shows the same state and
  cannot install twice.

## Consequences
- Users learn about new plugin and dashboard releases and install them without leaving SimHub.
- Releases must keep these asset names and layouts. Both repositories' READMEs say so. A release that adds a plugin
  file needs that name in the allow-list of the release before it.
- Version 1.0.0 has no updater, so 1.1.0 is installed by hand once.
- A dashboard update replaces the folder: edits made in Dash Studio survive only in the backup zip, and the notice
  says where it is.
- The digest proves the download is undamaged, not who made it. Anyone with access to the GitHub account can ship code
  that runs on every user's PC who clicks Install. Signing is a separate, deferred decision.
- With a GitHub-API rate limit, a check fails with a message and the next check (an hour later at most) works.

## Amendment (2026-12-21): deleting the dashboard's old copies
Every update keeps a zip of the dashboard it replaced, and SimHub's own import does the same, so they pile up in
`DashTemplates` (the owner had 7 `System Monitor_<stamp>.zip`). The owner asked for a way to clear them from the page,
the same as TruckSimulator's Trucker Information block.

- **What counts as an old copy:** a file in `DashTemplates` named exactly `System Monitor_<yyyyMMdd>_<HHmmss>.zip` or
  `System Monitor_<yyyyMMdd>_<HHmmss>_<n>.zip` (the dashboard's name as is, `.zip` in any case). Other dashboards'
  zips, look-alikes such as `System Monitor Test_<stamp>.zip`, and folders are left alone (Core
  `Dashboards/DashboardBackups`).
- **The page:** the installed System Monitor block has a row *Old copies* with their number and size ("None",
  "1 zip, 1.3 MB", "7 zips, 9.0 MB") and **Delete** while there are any. The list is read again on every refresh of
  the block and after Delete. Delete waits while the dashboard installs, because an install writes a new copy.
- **Delete** moves every listed copy to the Recycle Bin (`Microsoft.VisualBasic.FileIO.FileSystem.DeleteFile`,
  `SendToRecycleBin`), without asking, so a copy deleted by mistake can be restored. A copy that cannot be moved is
  kept; a line under the block says how many and why the first one failed. The installed dashboard is never touched.
- **Nothing is automatic:** updates keep making copies, and nothing limits how many are kept.
