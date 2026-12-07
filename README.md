# Wind Unifier 1.4

**One shared wind for KSP's weather mods — so they stop fighting over what the aircraft feels.**

With FAR, NaturalWeather (NW), KerbalWeatherProject (KWP) and Nature's Fury (NF) installed together, the wind comes from several places at once:

- FAR feels one wind while the weather panel shows another;
- NW and KWP each blow their own;
- NF already pushes the craft during a tornado, then FAR pushes it again — double the force;
- some combinations zero the wind entirely when one mod is missing.

Wind Unifier merges them at runtime into a single wind shared by FAR, the KWP panel and any API consumer.
**It never edits another mod's files** — delete it and everything is back to normal.

`KSP 1.12.5` · requires Harmony · optional NW / KWP / FAR / NF / EVE · MIT

## What you get

- **One wind** — FAR's forces and the wind KWP's panel shows read the same value whenever NW is installed and on; smoke / particles using the API see it too. With NW off, the panel keeps KWP's own wind.
- **Works with mods missing** — NW when it is on; KWP's climate wind when NW is absent or switched off; zero if neither.
- **Never steals another mod's wind** — with no usable source it leaves FAR's wind alone.
- **No double-counted tornadoes** — when NF reports a tornado or strong wind, NF is the only authority: FAR reads zero, while smoke still follows the storm.
- **Stronger wind in clouds** (optional) — ×1.25 inside volumetric clouds, direction unchanged.

## Install

1. Install **Harmony** (HarmonyKSP on CKAN). Without it the plugin does not load.
2. Copy the `WindUnifier` folder (from the zip, or `GameData/WindUnifier` in the repo) into `KSP/GameData/`.
3. Start KSP. This line in the log means it loaded:

   ```
   [WindUnifier] init: sources nw=True kwp=climate_api far=True nf=True eve=True slot=unified patches=8/8
   ```

4. No ModuleManager config needed.

CKAN users: search for `Wind Unifier`.

## How it picks the wind

**NW installed, its weather switch on:**

- Wind is non-zero → use NW's live wind.
- Wind is zero (NW's own gating: landed, too high, wrong body…) → **zero**. KWP is not used to fill in, so a wind you switched off in NW stays off.

**NW not installed, or its weather switch off:**

- KWP available → KWP climate wind (Kerbin only).
- Otherwise → zero.

KWP only has **Kerbin** data; other bodies only get NW's wind (or zero if NW is off).

**NF is not part of this chain.** Normally it only affects visuals; only a tornado or a strong local wind puts NF in charge — see below.

## Tornado takeover (new in 1.4)

In flight, Wind Unifier checks NF every 0.5 s. NF takes over when it is still publishing data and pushing the craft, and either of these is true:

- vortex nearby: `VortexProx > 0.05`, or
- strong wind: `WindNow > 15 m/s`

While NF owns the wind:

- **FAR reads zero** — NF already applies its own force; letting FAR see the wind too would double it.
- **The API returns NF's wind** — smoke, particles and other mods see the storm, magnitude capped by `maxTotal`.
- Once the storm passes (vortex ≤ 0.03 and wind ≤ 12 m/s) the takeover ends and FAR gets its original wind back.

To disable: set `nfTakeoverK` to `0` in the cfg (the 0.4.0 behaviour).
No takeover when NF has `windPhysics` off; Wind Unifier never changes NF's settings.

## What each mod combination does

| Installed | Wind the aircraft feels | Notes |
|---|---|---|
| NW + KWP + FAR | NW; KWP only when NW is off | Full feature set |
| NW + FAR | NW | KWP panel / humidity patches skipped |
| KWP + FAR, no NW | KWP climate wind (Kerbin) | Main setup without NW |
| FAR only | FAR's original wind | No takeover at all |
| NW installed but weather off, no KWP | FAR's original wind (zero if none) | At startup: API returns zero, FAR slot untouched |
| NF only, normal weather | FAR's original wind | NF keeps its own forces |
| NF only, tornado / strong wind | NF's wind | FAR reads zero, no double count |
| `enabled = false` | Restored | Plugin steps aside |

## Configuration

File: `GameData/WindUnifier/WindUnifier.cfg`. Restart KSP after editing — there is no in-game UI.

| Key | Default | What it does | When to change it |
|---|---|---|---|
| `enabled` | `true` | Master switch | Temporarily take Wind Unifier out of the loop |
| `weight` | `0.55` | How strongly KWP climate shapes NW's base state | Lower it if NW's own weather looks flattened; `1.0` suppresses NW's variation |
| `eveCloudGain` | `0.25` | Wind bonus inside clouds | `0` = off; raise it if in-cloud wind feels too weak |
| `maxTotal` | `250` | Total wind cap (m/s) | `0` = no cap; lower it if extreme weather throws aircraft around |
| `nfTakeoverK` | `1` | Tornado takeover switch | `0` = off (old behaviour) |
| `onlyKerbin` | `true` | Use KWP only on Kerbin | Normally leave it |
| `debugHud` | `false` | Show the current wind on screen every second | Turn on when troubleshooting |

## Troubleshooting

Look for lines starting with `[WindUnifier]` in `KSP.log`:

- `init: sources ...` on startup — which mods were found.
- `state: ...` every 60 s in flight — which wind is in use.
- One line each time the tornado takeover starts or ends (no spam):

  ```
  [WindUnifier] mode=nf-takeover active=True (vortexProx=1.000, windNow=45.2)
  ```

**Wind is always zero?** Check the `init` line:

- `nw=False kwp=none`: neither source was found — check the mods are installed correctly.
- `nw=True` but wind is zero: NW is on and has decided there should be no wind (landed, too high, wrong body). To use KWP instead, switch NW's weather off.

**FAR reads zero during a tornado?** That is expected — see "Tornado takeover" above.

**KWP panel temperature / pressure unchanged?** Only wind follows the unified value; temperature, pressure and cloud cover stay KWP's own.

## Known limitations

- KWP is a **climatology** (month / season averages), not live weather; it provides the regional tendency, NW provides day-to-day variation.
- KWP has Kerbin data only; other bodies have no climate wind.
- The KWP panel and humidity patches only run while NW is ready (installed and on); with NW off the panel keeps KWP's own values.
- NF tornadoes do not enter FAR aerodynamics — the craft is pushed by NF's direct forces.
- The takeover uses NF's wind at the **active vessel**; other loaded vessels see the same storm wind.
- If NW is switched off mid-flight and KWP is not installed, the FAR slot is not restored automatically: FAR reads zero until another mod sets the slot or a source returns. Starting with NW off is handled correctly.
- No in-game UI; edit the cfg and restart.

## Uninstall / rollback

Delete `GameData/WindUnifier/`. Nothing outside that folder is touched.
Restart and FAR uses its original wind again; the plugin stores no persistent state.
Rolling back to an older version: delete the folder, restore the previous `GameData/WindUnifier/`.

## For mod authors

```csharp
using WindUnifier;

bool active = API.IsActive;
string status = API.Status;
Vector3 aero   = API.UnifiedWind(body, part, position);  // NW → KWP; NF wind during a takeover
Vector3 visual = API.VisualWind(body, part, position);   // larger of unified and NF wind
```

**Do not feed `VisualWind()` into FAR or any aerodynamic force** — NF already applies its own force; using it again would double-count.
Check `API.Status` (prefix `nf-takeover`) to tell the modes apart.

## Technical details

Patches, the fallback chain, FAR slot capture / restore and edge cases: [`TECHNICAL.md`](TECHNICAL.md) (Chinese).

## Credits

Developed by ThreeMACH. Implementation, testing and documentation assisted by DeepSeek V4.1 Flash.
