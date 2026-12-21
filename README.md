# DevDogs System Info (SimHub plugin)

Reads HWiNFO64's shared memory and publishes the values as hardware-agnostic SimHub properties
(`DDSystemInfoPlugin.CPU.Temperature`, `DDSystemInfoPlugin.GPU.HotSpot`, ...), so a dashboard works on any PC
without model names in its bindings. Built for `DevilDogTG/SimHub.Dashboard.SystemMonitor`.

Every HWiNFO-backed key (CPU, GPU, VRAM, RAM, FPS, disk, network) is listed in
`src/DevDogs.SystemInfo.Core/Publishing/PublishedProperties.cs`; values are `null` while HWiNFO is not running.

## Requirements

- SimHub 9.x
- HWiNFO64 with **Shared Memory Support** enabled (Settings > General). HWiNFO **free** turns shared memory off after
  12 hours; HWiNFO Pro has no limit.

## Properties

| Property | Type | Meaning |
|---|---|---|
| `DDSystemInfoPlugin.Status.Connected` | bool | HWiNFO is running and publishing shared memory |
| `DDSystemInfoPlugin.Process.<name>.Running` | bool | A process with that name runs, for each watched name (default `obs64`) |

## Updates and the System Monitor dashboard

The plugin's page (left menu **System Info**) checks GitHub for a newer release of the plugin and of the
[System Monitor](https://github.com/DevilDogTG/SimHub.Dashboard.SystemMonitor) dashboard. It checks the first time
the page opens in a SimHub session (*Check for updates when this page opens*, on by default) and when you click
**Check now**. Nothing is installed until you click.

- **Plugin:** **Install** downloads the release zip, checks it against GitHub's SHA-256, and replaces the plugin files.
  SimHub keeps running the old version until you click **Restart SimHub**.
- **Dashboard:** when System Monitor is missing, the page offers to install it (**Not now** hides that offer from
  automatic checks). When a newer version is out, it offers **Update**. The copy you had is kept as
  `DashTemplates\System Monitor_<date>_<time>.zip`, and SimHub shows the new dashboard at once. Only fonts it adds to
  `DashFonts` need a restart.
- **Backups:** the dashboard's block shows how many of those zips there are and their size. **Show** lists them,
  newest first, with the version each holds, when it was made and its size. **Restore** puts one back (the dashboard you
  have is kept as a backup first). **Delete** and **Delete all** move them to the Recycle Bin. The installed dashboard
  stays. Only files named exactly `System Monitor_<date>_<time>.zip` count, so other dashboards' zips are never touched.
- **Update channel:** *Stable* offers releases only. *Pre-release* also offers dev builds (`-dev.N`) of both.

Version 1.0.0 has no updater: install 1.1.0 by hand once. Design: [ADR-0004](docs/adr/ADR-0004-update-plugin-and-dashboard-from-github-releases.md).

## Disk and network

HWiNFO's `Drive:` and `Network:` sensors become these properties ([ADR-0005](docs/adr/ADR-0005-drive-slots-and-summed-network-rates.md)):

| Property | Unit | Meaning |
|---|---|---|
| `DDSystemInfoPlugin.Disk.Count` | | Physical drives found (virtual disks, such as WSL's, are left out) |
| `DDSystemInfoPlugin.Disk.<n>.Activity` | % | Busy time of drive n, for n = 1 to 4 |
| `DDSystemInfoPlugin.Disk.<n>.ReadRate`, `.WriteRate` | MB/s | Read and write rate of drive n |
| `DDSystemInfoPlugin.Disk.<n>.Letter`, `.Name` | text | Drive letters (`C:`, or empty) and model of drive n |
| `DDSystemInfoPlugin.Disk.ReadRate`, `.WriteRate` | MB/s | Read and write rate of every drive added up |
| `DDSystemInfoPlugin.Network.Download`, `.Upload` | Mbps | Every adapter HWiNFO lists, added up |
| `DDSystemInfoPlugin.Network.Scale` | Mbps | Highest download or upload of the last 60 s, rounded up to 1, 2 or 5 x 10^n (at least 1): one range for both network lines |

Drives are numbered by drive letter, drives without one last, so drive 1 is usually `C:`. Slots past the last drive
are `null`, so a dashboard can hide their lines.

## Framerate and frame pacing

From RivaTuner Statistics Server (RTSS) when it runs, otherwise from HWiNFO's PresentMon (the app in front)
([ADR-0007](docs/adr/ADR-0007-frame-times-from-fps-and-a-stutter-count-per-update.md)). When RTSS renders but leaves
its 1% low at 0, all three FPS values come from PresentMon instead, as long as PresentMon's lows are live and none of
them is overridden ([ADR-0008](docs/adr/ADR-0008-fps-values-from-a-source-with-live-lows.md)):

| Property | Unit | Meaning |
|---|---|---|
| `DDSystemInfoPlugin.FPS.Current` | FPS | Average framerate |
| `DDSystemInfoPlugin.FPS.Low1`, `.Low01` | FPS | 1% and 0.1% low: framerate of the slowest 1% and 0.1% of frames |
| `DDSystemInfoPlugin.FrameTime.Average` | ms | 1000 / `FPS.Current` |
| `DDSystemInfoPlugin.FrameTime.High1`, `.High01` | ms | 1000 / `FPS.Low1` and 1000 / `FPS.Low01`: how long the slowest frames took |
| `DDSystemInfoPlugin.Stutter.Count` | | HWiNFO updates in the last 60 s whose slowest 0.1% of frames took at least twice the average frame time |

Frame times are `null` while the framerate is 0 (RTSS running but not hooked into a game). HWiNFO updates about every
2 s with summary values, not single frames, so `Stutter.Count` counts bad 2-second stretches (at most 30 a minute),
not stuttered frames.

## Watched processes

The plugin's page in SimHub (left menu **System Info**) holds the list of process names to watch: names without
`.exe`, separated by commas or new lines, matched case-insensitively. Each publishes
`DDSystemInfoPlugin.Process.<name>.Running`, for example `DDSystemInfoPlugin.Process.obs64.Running` for OBS Studio.
Processes are checked every 2 seconds on a background timer, never per frame. **Apply** saves the list and publishes
new names at once; a removed name keeps its property (always false) until SimHub restarts.

The list is saved in SimHub's `PluginsData\Common\DDSystemInfoPlugin.Settings.json` as `WatchedProcesses`
(one string, for example `"obs64, Discord"`).

## Build

Needs the .NET 10 SDK and SimHub installed (its assemblies are referenced from the install folder, found through
`HKCU\Software\SimHub`; override with `-p:SimHubPath=...`).

```powershell
dotnet build -c Release
dotnet test -c Release
```

Deploy to the local SimHub (close SimHub first, it locks loaded plugin DLLs):

```powershell
dotnet build src/DevDogs.SystemInfo -c Release -p:DeployToSimHub=true
```

On the next start SimHub asks whether to enable the new plugin.

## Releasing

The page installs only what matches ADR-0004, so every release must:

1. Bump `<Version>` in `Directory.Build.props`.
2. Build the package with `./build/New-ReleasePackage.ps1`. It writes `artifacts/DevDogs.SystemInfo-v<version>.zip`
   with the two DLLs at its root.
3. Tag `v<version>` and attach that zip unchanged: `gh release create v<version> --verify-tag <zip>`. A dev build is
   tagged `v<version>-dev.N` and published with `--prerelease`.

A release that adds a file to the zip needs its name in `UpdatePackage.AllowedFiles` in the release before it.

## Sensor dumps (help with other hardware)

Matching rules are tested against recorded HWiNFO dumps. With HWiNFO running:

```powershell
dotnet run --project tools/HwinfoDump -c Release -- --resolve      # what each property binds to on this PC
dotnet run --project tools/HwinfoDump -c Release -- my-pc.json     # write a fixture
```

The fixture drops drive serial numbers and HWiNFO renames. Fixtures live in `tests/DevDogs.SystemInfo.Core.Tests/Fixtures/`.

## Layout

| Path | Target | Contents |
|---|---|---|
| `src/DevDogs.SystemInfo.Core` | netstandard2.0 | Shared-memory reading, sensor matching; no SimHub dependency |
| `src/DevDogs.SystemInfo` | net48 | SimHub plugin `DDSystemInfoPlugin` |
| `tests/DevDogs.SystemInfo.Core.Tests` | net10.0 | xUnit tests for Core, replaying recorded dumps |
| `tools/HwinfoDump` | net10.0 | Writes a redacted fixture from the live HWiNFO; `--resolve` prints the bindings |
| `docs/adr` | | Design decisions |
