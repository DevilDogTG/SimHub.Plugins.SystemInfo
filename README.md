# DevDogs System Info (SimHub plugin)

Reads HWiNFO64's shared memory and publishes the values as hardware-agnostic SimHub properties
(`DDSystemInfoPlugin.CPU.Temperature`, `DDSystemInfoPlugin.GPU.HotSpot`, ...), so a dashboard works on any PC
without model names in its bindings. Built for `DevilDogTG/SimHub.Dashboard.SystemMonitor`.

Every HWiNFO-backed key (CPU, GPU, VRAM, RAM, FPS) is listed in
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
