# ADR-0008: Take the FPS values from a source whose lows are live

- Status: accepted
- Date: 2026-12-19

## Context
The FPS rules bind RTSS first and PresentMon second, and a rule binds the first reading that exists, not the first
with a sensible value (ADR-0003). On the owner's PC (2026-12-19) RTSS rendered while leaving its lows at 0:

| HWiNFO reading | Value |
|---|---|
| RTSS `Framerate` | 39.9 FPS |
| RTSS `Framerate 1% Low`, `Framerate 0.1% Low` | 0 FPS |
| PresentMon `Framerate Presented (avg)` | 80.1 FPS |
| PresentMon `Framerate Presented (1% low)`, `(0.1% low)` | 78.9 FPS |

So `FPS.Low1` and `FPS.Low01` were 0, System Monitor's pacing score (`FPS.Low1 / FPS.Current`) read 0%, and
`FrameTime.High1` / `FrameTime.High01` were `null`. The two tools also disagree on the framerate itself: RTSS shows
the app it hooked, PresentMon the app in front.

## Decision
- `FPS.Current`, `FPS.Low1` and `FPS.Low01` always come from one tool, never a mix.
- They come from PresentMon when the bound source renders (`FPS.Current` > 0) with no 1% low (0 or missing) while
  PresentMon's framerate and 1% low are both above 0. Otherwise they stay as bound. The check runs on every HWiNFO
  update, so RTSS wins again as soon as its lows are live.
- An override on any of the three keeps all three as bound: the user chose the source.
- PresentMon's values are read through three internal rules (`PresentMon.FPS.Current`, `.Low1`, `.Low01`) that are not
  published. Frame times and `Stutter.Count` (ADR-0007) follow, because they are computed from the switched values.

## Consequences
- With RTSS running but not hooked into a game (framerate 0) nothing changes: the values stay at RTSS's 0, so a
  dashboard still hides its framerate while no game renders.
- After a switch the framerate is the app in front (PresentMon), which can differ from the app RTSS hooked.
- Why RTSS left its lows at 0 was not established; it may compute them only while its own framerate statistics run.
