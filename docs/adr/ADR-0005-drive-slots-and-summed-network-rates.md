# ADR-0005: Publish drives as numbered slots and network rates as summed Mbps

- Status: accepted
- Date: 2026-12-18

## Context
System Monitor's centre graphs move to Load, Disk and Network. HWiNFO reports one `Drive: <model> (<serial>) [<letters>]`
sensor per drive (activity %, read / write MB/s) and one `Network: <adapter>` sensor per adapter (download / upload
KB/s, where KB is 1024 bytes). A PC has any number of each, and a SimHub chart draws exactly one value, so a dashboard
needs a fixed set of property names to bind its lines to.

On the owner's PC two adapters (Wi-Fi and Ethernet) carried traffic at the same time, and HWiNFO also lists
`Drive: Msft Virtual Disk`, a VHDX whose I/O lands on a physical drive as well. HWiNFO has no link speed, so there is no
natural 100 % for network traffic, and two auto-ranged charts laid over each other each pick their own range.

## Decision
- **Drives are numbered slots**: `Disk.<n>.Activity`, `.Letter`, `.Name`, `.ReadRate`, `.WriteRate` for n = 1..4, plus
  `Disk.Count`. Slots are ordered by first drive letter, drives without one last, then by HWiNFO instance; virtual disks
  (`Virtual Disk` in the name) are left out. Slots past the drives found are `null`.
- **Totals are sums**: `Disk.ReadRate` / `Disk.WriteRate` add every physical drive; `Network.Download` /
  `Network.Upload` add every adapter HWiNFO lists. Network is published in Mbps (10^6 bit/s), the unit internet plans
  and link speeds use; disk stays in MB/s.
- **The plugin publishes the network scale**: `Network.Scale` is the highest download or upload rate of the last 60 s,
  rounded up to 1, 2 or 5 x 10^n Mbps and never below 1 Mbps, so both network lines can share one fixed range.

## Consequences
- A dashboard binds fixed names and hides a slot's line while it is `null`; it works on any PC with up to four drives.
  More slots can be added later without breaking anyone (minor version).
- Slot numbers follow drive letters, so reassigning a letter in Windows can move a drive to another slot.
- An adapter that repeats another one's traffic (a VPN or virtual switch, if HWiNFO lists it) is counted twice. The
  owner's PC has none, so this is unverified.
- The scale shrinks 60 s after a peak; a chart that shows more than 60 s of history clips older peaks until then.
