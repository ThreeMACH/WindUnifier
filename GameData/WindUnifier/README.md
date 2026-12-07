# Wind Unifier 1.4

[中文说明](README.zh.md) · [Changelog](https://github.com/ThreeMACH/WindUnifier/blob/main/CHANGELOG.md)

**One shared wind for FAR, NaturalWeather, Kerbal Weather Project and Nature's Fury — so the weather mods stop fighting.**

FAR = Ferram Aerospace Research; NW = NaturalWeather; KWP = Kerbal Weather Project; NF = Nature's Fury.

## The problem

Install a few weather / aero mods together and the wind disagrees with itself:

- FAR makes the aircraft feel one wind; the weather panel shows another;
- NW and KWP each blow their own;
- NF already pushes the craft in a tornado, then FAR pushes it again — double force;
- some combinations zero the wind when one mod is missing.

Wind Unifier joins them into one wind at runtime, shared by FAR, the KWP panel and smoke / particles.
It never edits another mod's files — delete it and everything is back to normal.

## How it works

**Normal weather, in this order:**

1. NW is on and has wind → use NW's live wind.
2. NW is absent or its weather is switched off → use KWP's climate wind (Kerbin only).
3. Neither → zero.

If NW is on but reports no wind (landed, too high, wrong body), the result is zero — KWP is not used to fill in, so a wind you switched off in NW stays off.

**NF is not part of that order.** Normally it only drives visuals. During a tornado or strong local wind, NF takes over:

- FAR reads zero — NF applies its own force, so it is not counted twice;
- smoke and particles see NF's wind.

The takeover ends when the storm passes, and FAR gets its original wind back.

**It does not steal another mod's wind.** When no usable source exists, Wind Unifier leaves FAR's wind alone.

## Common setups

| Installed | Wind the aircraft feels |
|---|---|
| NW + KWP + FAR | NW; KWP when NW is off |
| KWP + FAR, no NW | KWP climate wind |
| FAR only | FAR's original wind |

During an NF tornado or strong wind, the aircraft feels NF's wind.

## Install

1. Install Harmony (HarmonyKSP).
2. Put the `WindUnifier` folder into `KSP/GameData/`.
3. Start the game; `[WindUnifier] init` in the log means it loaded.

No ModuleManager needed. On CKAN, search for `Wind Unifier`.

## Settings

Edit `GameData/WindUnifier/WindUnifier.cfg`, then restart the game. Usually you do not need to change anything.

| Key | Default | What it does |
|---|---|---|
| `enabled` | true | Master switch |
| `weight` | 0.55 | How strongly KWP climate shapes NW |
| `eveCloudGain` | 0.25 | Wind bonus inside clouds (0 = off) |
| `maxTotal` | 250 | Total wind cap, m/s (0 = no cap) |
| `nfTakeoverK` | 1 | Tornado takeover (0 = off) |

The other two (`onlyKerbin`, `debugHud`) are documented in [TECHNICAL.md](https://github.com/ThreeMACH/WindUnifier/blob/main/TECHNICAL.md) (Chinese).

## Uninstall

Delete `GameData/WindUnifier/` and restart.

## Notes

Implementation, logs and the public API: [TECHNICAL.md](https://github.com/ThreeMACH/WindUnifier/blob/main/TECHNICAL.md) (not needed to play).

Developed by ThreeMACH, with implementation, testing and documentation assistance from DeepSeek V4.1 Flash.
