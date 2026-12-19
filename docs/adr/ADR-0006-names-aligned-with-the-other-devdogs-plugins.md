# ADR-0006: Names aligned with the other DevDogs plugins

- Status: accepted
- Date: 2026-12-19

## Context
The DevDogs plugins name things the same way (Navigation Dash ADR-0005, 2026-11-15): Company DevDogs, Product = the
assembly name, Core namespaces under `DevDogs.<Name>.Core`. Truck Simulator, Navigation Dash and Web Devices follow it.
SystemInfo kept its first names through 1.0.0 to 1.2.0:

| | Other DevDogs plugins | SystemInfo up to 1.2.0 |
|---|---|---|
| Core namespaces | `DevDogs.<Name>.Core.*` | `DevDogs.SystemInfo` and `DevDogs.SystemInfo.{Dashboards,Hardware,Hwinfo,Matching,Processes,Publishing,Updates}` |
| Company | DevDogs | not set, so the SDK used the author, DevilDogTG |
| Product | `DevDogs.<Name>` | DevDogs System Info |
| Copyright | Copyright (c) 2026 DevDogs | not set |

## Decision
- Core's root namespace is `DevDogs.SystemInfo.Core`, its folders `DevDogs.SystemInfo.Core.Dashboards`, `.Hardware`,
  `.Hwinfo`, `.Matching`, `.Processes`, `.Publishing` and `.Updates`.
- `Directory.Build.props` sets Company `DevDogs`, Product `DevDogs.SystemInfo` and Copyright `Copyright (c) 2026 DevDogs`.
- Unchanged: the plugin class `DDSystemInfoPlugin` and its properties (ADR-0002), the plugin's namespaces
  `DevDogs.SystemInfo` and `DevDogs.SystemInfo.UI`, the assembly names, the name in SimHub (DevDogs System Info), the left
  menu title (System Info) and the author (DevilDogTG).

## Consequences
- Nothing outside the repo used the old namespaces: dashboards bind property names, SimHub stores the settings under
  the plugin class and key with no type names, and the updater matches DLLs by file name. Users see no change apart
  from the DLL file details (Company, Product, Copyright).
- The tool `tools/HwinfoDump` keeps its project name and `DevDogs.SystemInfo.Tools` namespace; the shared naming does
  not cover tools.
