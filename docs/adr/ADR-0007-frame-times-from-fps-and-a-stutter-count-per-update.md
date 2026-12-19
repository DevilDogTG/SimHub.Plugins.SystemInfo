# ADR-0007: Derive frame times from the FPS values and count stutter per HWiNFO update

- Status: accepted
- Date: 2026-12-19

## Context
System Monitor wants a frame-time graph and a better stutter signal than `FPS.Low1 / FPS.Current`. HWiNFO hands
over only window statistics, about every 2 s (polling period 2000 ms on the owner's PC), never single frames.

What HWiNFO lists (owner's PC, 2026-12-19):
- `RTSS`: `Framerate`, `Framerate 1% Low`, `Framerate 0.1% Low` (FPS) and `Frame Time` (ms). With no game hooked the
  framerates read 0, while `Frame Time` keeps its last value (343.5 ms over 8 updates).
- `PresentMon` (foreground app): framerates and frame times, avg / 99% / 1% / 0.1% and lows, presented and displayed.
  Its 99% frame time matches 1000 / its 1% low FPS (40.47 ms against 40.75 ms).

The FPS rules take RTSS first and PresentMon only without RTSS, so on a PC that runs RTSS every FPS value comes from
RTSS, which has no 1% or 0.1% frame-time reading.

## Decision
- **Frame times are the FPS values in ms**: `FrameTime.Average` = 1000 / `FPS.Current`, `FrameTime.High1` = 1000 /
  `FPS.Low1`, `FrameTime.High01` = 1000 / `FPS.Low01` (new rule: RTSS `Framerate 0.1% Low`, else PresentMon
  `Framerate Presented (0.1% low)`). They always come from the same tool as the FPS values, follow FPS overrides, and
  are `null` at 0 FPS. No `Quantity` for ms is needed.
- **`Stutter.Count`** is the number of HWiNFO updates in the last 60 s with a hitch: an update whose slowest 0.1% of
  frames took at least twice the average frame time (`FPS.Low01 <= FPS.Current / 2`). Each update counts once, even
  when HWiNFO's values are recomputed. `null` without RTSS and PresentMon.

## Consequences
- A dashboard can draw `FrameTime.Average` and `FrameTime.High01` on one graph; the gap between them is the pacing.
- `Stutter.Count` counts bad updates (about 2 s each, at most 30 a minute), not stuttered frames: two hitches in one
  update count once. How long one hitch shows up depends on the source's window: PresentMon's values change every
  update; RTSS's lows were not checked with a game hooked, and if RTSS keeps a longer window, one hitch counts for
  several updates.
- RTSS's own `Frame Time` (one frame, stale after the game closes) and PresentMon's ms readings are not published.
