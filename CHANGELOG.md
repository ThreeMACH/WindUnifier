# Changelog

Only user-visible changes; patches and edge cases live in [`TECHNICAL.md`](TECHNICAL.md) (Chinese).
Newest first.

## 1.4 — 2026-12-07

**Tornadoes are no longer double-counted.**
(Previously published as 0.4.1; renumbered so the latest release sorts above 1.0.)

### Added

- Nature's Fury owns the wind during a tornado or strong local wind: FAR reads zero (NF applies its own force) while the API and smoke follow NF's wind.
- New config key `nfTakeoverK`: `0` = takeover off (0.4.0 behaviour), `1` = on (default).

### Changed

- NF state is polled every 0.5 s; takeover starts at vortex > 0.05 or wind > 15 m/s, and ends at vortex ≤ 0.03 and wind ≤ 12 m/s, so it cannot flap around the threshold.
- One log line on entering and one on leaving; nothing per frame.
- The on-screen debug HUD now shows the wind actually in effect (source, horizontal speed, direction, visual wind, NF wind, city value) instead of only the climate injection value.
- KWP climate injection fades linearly to zero at 200 km from the vessel; beyond that NW shapes the wind itself.
- In-cloud bonus falls back to KWP cloud cover when EVE sampling is unavailable, instead of silently doing nothing.

### Fixed

- An incorrect longitude conversion made KWP sample the wrong grid cell, producing local 250–300 m/s winds.
- Removed a dead KWP fallback path (it referenced an interface KWP does not expose); no behaviour change.
- One optional mod failing to resolve no longer disables the whole plugin (a single warning is logged instead).

### Behaviour change

- **KWP no longer fills in when NW is on but reports zero wind.** NW's zero is its own gating (landed, too high, wrong body), and filling it in bypassed the player's settings. KWP is now used only when NW is absent or its weather switch is off.
- **Strong winds are no longer capped at 60 m/s.** The old 60 m/s background cap was the only effective limit (the 250 m/s stage never triggered); `maxTotal` (default 250 m/s) is now the only cap, so extreme weather can produce much stronger wind.

### Upgrading

Overwrite `GameData/WindUnifier/`. The takeover is on by default; no cfg edit needed.

## 1.0 — 2026-11-05

Version-number-only release; same content as 0.4.0.

## 0.4.0 — 2026-11-05

First public release.

- One unified wind: NW first, KWP as fallback, zero if neither.
- Safe slot handling: FAR's original wind is left alone when no source exists; restored on shutdown or `enabled = false`.
- KWP climate injected into NW (`weight` 0.55).
- KWP panel wind follows the unified wind; humidity follows cloud cover and rain.
- In-cloud wind bonus (`eveCloudGain` 0.25).
- Layered caps: background 60 m/s, total 250 m/s (`maxTotal`).
- Public API: `IsActive` / `Status` / `UnifiedWind` / `VisualWind`.
- MIT license, CKAN metadata.

## 0.3.0 and earlier

No separate changelog (the repository only has full history from October 2026).
