# WindUnifier 0.4.1

One unified wind for **FAR**, **NaturalWeather (NW)** and **Kerbal Weather Project (KWP)** —
with a fallback chain that **never zeroes another mod's wind just because a wind mod is missing**.

WindUnifier does not edit any third-party mod file. Everything is done at runtime with
Harmony patches and reflection, and every optional source is probed before use.

## Features

| Feature | Behaviour |
|---|---|
| **Single aerodynamic wind** | Patches `FARAtmosphere.SetWindFunction`; the FAR slot points at `WindCore.UnifiedWind` while a source is available (or `WindCore.ZeroWind` during an NF takeover). A 1 s watchdog repairs the slot if KWP/NW overwrite it. |
| **Wind source fallback** | `NaturalWeather.Bridge.Wind` first; if it is absent or returns zero, KWP climatological wind (`climate_api.uwind/vwind/zwind`); otherwise zero. See the chain below. |
| **Safe slot handover** | Before the first takeover the current FAR wind delegate is saved. `enabled = false` and `Shutdown()` restore it. With no NW/KWP source the slot is **never touched** outside an NF takeover, so other mods keep their own wind. |
| **KWP → NaturalWeather** | Every 30 s a `CityWeather` built from KWP `getWind` / `getAmbientWx2D` is written to `NaturalWeather.Overrides.City`, and `CityWeight` returns `weight` (default 0.55) fading linearly to zero 200 km from the vessel. NW keeps running its own mesoscale model. |
| **KWP panel follows** | Patches `KerbalWxClimo/KerbalWxPoint.getWx3D()` and rewrites `[0]` = north, `[1]` = east, `[2]` = up to the unified wind. |
| **Humidity follows** | `getWx3D()[5]` and `getWx2D()[6]` become `max(KWP value, cloud/rain-derived value)`: > 0.5 cloud cover → 90–100 %, precipitation → 100 %. |
| **EVE cloud gain** | Samples the altitude band of EVE volumetric-cloud layers: in cloud, wind × (1 + eveCloudGain); direction is unchanged. When EVE sampling is unavailable, adds eveCloudGain × KWP cloud cover linearly. |
| **Single cap** | Total wind is clamped to `maxTotal` (default 250 m/s); `0` = no cap. |
| **Nature's Fury** | Left alone: NF keeps `windPhysics` and applies tornado forces itself. In normal weather NF wind is exposed only through `VisualWind`; while a storm is active the takeover below makes it the single authority. |
| **Nature's Fury takeover** | While NF reports a tornado or a strong local wind (`VortexProx > 0.05` or `WindNow > 15`, polled at 0.5 s), NF is the **only** wind authority: the FAR slot reads **zero** (NF applies its own force, so this avoids double counting) and `UnifiedWind()` returns NF's `WindDirWorld.normalized * WindNow`, clamped to `maxTotal`, so smoke and other consumers follow the storm. `nfTakeoverK = 0` restores the old 0.4.0 behaviour. |
| **Public API** | `WindUnifier.API` exposes `IsActive`, `Status`, `UnifiedWind()` and `VisualWind()` for other mods. |

## Wind source fallback chain (0.4.1)

```
enabled && Active ?
  ├─ NaturalWeather Bridge.Wind(vessel)        (dynamic weather, preferred)
  ├─ if zero → KWP climate_api 4-arg wind      (climatology, Kerbin only)
  └─ if still zero → zero
then: EVE cloud gain × maxTotal cap
```

Nature's Fury is deliberately **not** part of this chain. In normal weather it is only
used by `VisualWind()`:

```
VisualWind = the larger of (UnifiedWind, NaturesFury WindDirWorld × WindNow)
```

While a storm is active (`nfTakeoverK > 0` and NF sets `VortexProx > 0.05` or
`WindNow > 15`), the takeover inverts the roles instead of mixing the two winds:

```
FAR wind slot   → WindCore.ZeroWind          (NF applies its own AddForce)
UnifiedWind()   → WindDirWorld × WindNow     (smoke/KWP panel see the storm)
VisualWind()    → unchanged = max(UnifiedWind, NF wind)
```

NF is polled every 0.5 s of wall-clock time; the mode change is logged once per
transition. NF's `windPhysics` setting is never modified.

Details:

- **NW available**: its local wind is used; KWP fills in only when NW returns zero.
- **NW missing, KWP present**: `climate_api.uwind/vwind/zwind(lat, lon, alt, ut)` is called with
  latitude/longitude in **degrees** and altitude in **metres**; the ENU result is converted to
  world space with the local east/north basis. Older KWP builds that lack `climate_api` fall back
  to `climate_data.getWind(lat, lon, alt)` (`wx_wind`). `climate_data` has no 2-argument
  `uwind/vwind/zwind`; if a third rung is ever wanted, use
  `climate_data.getAmbientWx3D(lat, lon, alt)`, not the 2-argument `weather_api.uwind(alt, ut)`
  (that is a point forecast for the last launch site, with no lat/lon).
- **Neither NW nor KWP**: `UnifiedWind()` returns zero, but the FAR slot is **not** taken over.
  A missing wind mod therefore cannot zero the wind that FAR or another mod provides.
- KWP climate data exists for **Kerbin only**; `onlyKerbin = true` keeps other bodies untouched.

## Dependencies

| Dependency | Required? | Effect when missing |
|---|---|---|
| **Harmony (HarmonyKSP, 2.x)** | **Yes** | Plugin cannot load. No patches, no slot takeover. |
| KSP 1.12.5 | Yes | — |
| NaturalWeather | Optional | KWP climate wind is used directly. |
| KerbalWeatherProject | Optional | NW wind is used directly. |
| FerramAerospaceResearch | Optional | No FAR wind slot exists; the public API still works. |
| Nature's Fury | Optional | No takeover and no visual NF wind enhancement; NF itself is untouched. |
| EVE / EVE Redux + volumetric clouds | Optional | Cloud gain falls back to KWP cloud cover. |

## Installation

1. Install **HarmonyKSP** first.
2. Copy the `GameData/WindUnifier/` folder into your KSP `GameData/` folder.
3. Start KSP. The log should show the `[WindUnifier] init: sources ...` line.

No ModuleManager config is required.

## Configuration — `GameData/WindUnifier/WindUnifier.cfg`

| Key | Default | Meaning |
|---|---|---|
| `enabled` | `true` | Master switch. When `false`, the FAR slot is restored and all patches become no-ops. |
| `weight` | `0.55` | How strongly KWP climate sets NW's base state. `1.0` suppresses NW's own medium-scale variation. |
| `eveCloudGain` | `0.25` | In-cloud wind × (1 + eveCloudGain); when EVE sampling is unavailable, adds eveCloudGain × KWP cloud cover linearly. `0` disables it. |
| `maxTotal` | `250` | Single total wind cap (m/s); `0` = no cap. |
| `nfTakeoverK` | `1` | Nature's Fury takeover switch, clamped to 0..1. `0` = old behaviour (NF and NW/FAR both push); any value `> 0` = while NF reports a tornado or strong local wind, the FAR slot reads zero and `UnifiedWind()`/smoke see NF's wind. It is an enable switch, not a blend, so the two authorities never mix. |
| `onlyKerbin` | `true` | KWP ships Kerbin climate data only; do not query other bodies. |
| `debugHud` | `false` | Show `[WindUnifier] <status>` in the upper-left every second in flight. |

Restart KSP after editing the cfg; there is no in-game UI.

## Compatibility matrix

| Installed combination | `UnifiedWind()` | FAR wind slot | Notes |
|---|---|---|---|
| NW + KWP + FAR | NW (KWP if NW returns zero) | unified | Full feature set. |
| NW + FAR, no KWP | NW | unified | KWP panel/humidity patches are skipped. |
| KWP + FAR, no NW | KWP climate (Kerbin) | unified | 0.4.0's main fix. |
| FAR only, no NW/KWP | zero | **untouched** | No takeover; FAR/default or another mod's wind survives. |
| NW + KWP, no FAR | NW → KWP | no slot exists | API-only; nothing to take over. |
| NF only, normal weather, no NW/KWP/FAR | zero | untouched | NF keeps its own `windPhysics` forces. |
| NF only, tornado/strong wind, `nfTakeoverK > 0` | NF wind (capped) | `WindCore.ZeroWind` (if FAR exists) | Takeover zeroes FAR even without NW/KWP; the captured original delegate is restored on exit. |
| NF tornado / strong wind active, `nfTakeoverK > 0` | NF wind (capped) | `WindCore.ZeroWind` | NF pushes the vessel; FAR sees no wind; smoke sees NF wind. |
| `nfTakeoverK = 0` | NW → KWP | unified | 0.4.0 behaviour; NF and FAR may both push. |
| `enabled = false` | zero | original delegate restored | No zeroing of another mod's wind. |
| Harmony missing | — | untouched | Plugin does not load. |

The important distinction: a **zero API result** does not mean the FAR slot is zeroed.
When no aerodynamic source is installed, WindUnifier leaves the slot exactly as it found it —
except during an NF takeover, where the slot is deliberately pointed at `WindCore.ZeroWind`
(NF is the authority) and the captured original delegate is restored when the takeover ends.

## Logs

Look for these lines in `KSP.log`:

```
[WindUnifier] v0.4.1 started (NW -> KWP fallback, guarded FAR slot, NF takeover)
[WindUnifier] init: sources nw=True kwp=climate_api far=True nf=True eve=True slot=unified patches=6/6
[WindUnifier] slot original captured: KerbalWeatherProject.KerbalWxClimo.GetTheWind
[WindUnifier] climate injection ok: 12.3m/s 270deg @Kerbin
[WindUnifier] mode=nf-takeover active=True (vortexProx=1.000, windNow=45.2)
[WindUnifier] state: scene=FLIGHT slot=WindCore.ZeroWind city=True status=nf-takeover |v|=45.2m/s ...
[WindUnifier] mode=nf-takeover active=False (vortexProx=0.000, windNow=3.1)
[WindUnifier] slot restored: FAR default
```

`sources` fields:

- `nw=True/False` — NaturalWeather `Bridge.Wind` found.
- `kwp=climate_api | getWind | none` — best KWP fallback available.
- `far=True/False` — FAR `SetWindFunction` slot found.
- `nf=True/False` — Nature's Fury weather type found.
- `eve=True/False` — EVE clouds manager found.
- `slot=unified` — the FAR slot currently points at `WindCore.UnifiedWind`; `original` — it does not.
- `mode=nf-takeover active=True/False (vortexProx=…, windNow=…)` — logged once per takeover
  transition. While active the 60 s `state:` line shows `slot=WindCore.ZeroWind` and
  `status=nf-takeover ...`; the smoke/API wind is NF's.

## Public API

```csharp
using WindUnifier;

bool active = API.IsActive;
string status = API.Status;
Vector3 aero = API.UnifiedWind(body, part, position);   // NW -> KWP, or NF wind during takeover; capped
Vector3 visual = API.VisualWind(body, part, position);  // max(unified, NF), for FX only
```

Do **not** feed `VisualWind()` into FAR or aerodynamic forces: Nature's Fury already applies
its own forces, so using it aerodynamically would double-count tornadoes.

During a takeover `API.UnifiedWind()` returns NF's storm wind for smoke/visual consumers while
the FAR slot reads zero by design; check `API.Status` (prefix `nf-takeover`) or the transition
log line to tell the modes apart.

## Uninstall / rollback

1. Delete `GameData/WindUnifier/` entirely. No files outside that folder are touched.
2. If you are rolling back to 0.3.0, restore the backed-up `GameData/WindUnifier/` folder and
   restart KSP. The FAR slot always starts fresh on the next start; no persistent state is written.
3. If a previous session left the slot pointing at WindUnifier, shutting KSP down (or setting
   `enabled = false` and restarting) restores the original delegate via `RestoreSlot()`.

## Known limitations

- KWP is a **climatology** (month/season averages), not live weather. It provides the regional
  tendency; NW provides the day-to-day variation.
- KWP climate data covers **Kerbin only**. Other bodies only get NW wind (or zero if NW is absent).
- KWP panel: only wind (`[0..2]`) follows; temperature/pressure/cloud cover stay KWP values.
- When NW is installed but switched off (`Weather.On = false`) and KWP is also absent, the unified
  wind is zero. The FAR slot is still taken over because the NW assembly is present; use
  `enabled = false` in that configuration if another mod should own the slot.
- Nature's Fury tornadoes do not enter FAR aerodynamics; aircraft are pushed by NF's direct forces.
- The takeover uses the **active vessel's** NF wind (`KSPTornadoWeather` is vessel-relative), so
  other loaded vessels that FAR evaluates see the same storm wind. NF's `WindNow` includes ambient
  and turbulent wind, so a strong non-tornado gale (> 15 m/s) also triggers the takeover; the
  0.03 / 12 m/s exit thresholds prevent flapping. `nfTakeoverK = 0` restores 0.4.0 behaviour.
- NF's static API exposes only `WindDirWorld` (the **ambient** horizontal direction) and `WindNow`
  (total scalar magnitude including vortex/turbulence). The takeover returns that pair, as
  specified; it does not reconstruct the vortex tangential/vertical vector.
- If NF's own `windPhysics` is off (`PushesCraft = false`), the takeover stays off so FAR wind is
  not zeroed while NF is not pushing. WindUnifier never writes NF's settings.
- During a takeover the FAR slot is zeroed even when neither NW nor KWP is installed; another
  provider's delegate is captured first and restored when the takeover ends. Outside a takeover
  the 0.4.0 no-source promise is unchanged.
- No in-game UI; edit the cfg and restart.

---


When NaturalWeather, KerbalWeatherProject, FerramAerospaceResearch, and Nature's Fury are installed simultaneously, regional wind direction will reference the regional winds from KerbalWeatherProject, while NaturalWeather will be used to apply forces to the vessel. If NaturalWeather is not installed, KerbalWeatherProject will be used instead.

When Nature's Fury is installed and a localized storm or weather event generated by Nature's Fury occurs, the wind created by Nature's Fury will take effect on the vessel once it enters the affected area.

## 中文附录

### 这个 mod 做什么

把 KWP 气候、自然天气（NW）和 FAR 的风统一成一份可解释的合成风：

- **NW 优先**：有 NW 时用它的实时局地风。
- **KWP 兜底**：NW 缺失或返回零时，用 KWP `climate_api` 的气候风（经纬度单位为**度**，高度为米）。
- **NF 接管（0.4.1）**：平时 NF 只进入 `VisualWind()`；当 NF 报告龙卷或强风
  （`VortexProx > 0.05` 或 `WindNow > 15`，每 0.5 s 墙钟轮询）时，NF 成为**唯一**风源：
  FAR 槽指向 `ZeroWind`（读数为零，NF 自己 `AddForce`，因此不会双算），
  `UnifiedWind()` 返回 `WindDirWorld × WindNow`（按 `maxTotal` 限幅），烟雾等消费者看到风暴风。
  `nfTakeoverK = 0` 恢复 0.4.0 旧行为。**不修改 NF 的任何设置**（`windPhysics` 保持 1）。
- **FAR 槽保护**：接管前保存原始委托；`enabled=false` 或插件关闭时恢复。非 NF 接管时，
  没有任何风源就**完全不接管**，不会把别的 mod 的风清零。
- 另有：KWP 气候注入 NW（按飞船经纬度 200 km 线性淡出）、KWP 面板跟随、湿度跟随、单一总上限 `maxTotal`（默认 250；0=不限）。
- 云增益：穿云时风 ×(1+eveCloudGain)；EVE 采样不可用时按 KWP 云量线性加成。

### 依赖

- **必需**：KSP 1.12.5、Harmony（HarmonyKSP 2.x）。
- **可选**：NaturalWeather、KerbalWeatherProject、FerramAerospaceResearch、Nature's Fury、
  EVE / EVE Redux + 体积云。

缺 Harmony 时插件无法加载；缺 NW 或 KWP 时仍有一个风源；两个都缺时 API 返回零，但
**FAR 槽保持原样**。

### 安装 / 回滚

把 `GameData/WindUnifier/` 复制进 KSP 的 `GameData/`。回滚就删除这个目录，或换回旧版
`GameData/WindUnifier/`。插件不写任何持久化状态，重启即恢复。

### 配置

`WindUnifier.cfg`：`enabled`、`weight`、`eveCloudGain`、`maxTotal`、`nfTakeoverK`、
`onlyKerbin`、`debugHud`。改完重启 KSP，无游戏内 UI。

### 日志

`[WindUnifier] init: sources nw=True kwp=climate_api far=True nf=True eve=True slot=unified`
能一眼看出当前有哪些风源、FAR 槽是否已接管。`slot=original` 表示未接管。

NF 接管切换各打一行（只在切换时打，不刷屏）：

```
[WindUnifier] mode=nf-takeover active=True (vortexProx=1.000, windNow=45.2)
[WindUnifier] mode=nf-takeover active=False (vortexProx=0.000, windNow=3.1)
```

接管期间 60 s 状态行显示 `slot=WindCore.ZeroWind`、`status=nf-takeover ...`。

### 已知限制

KWP 是气候平均而非实时天气；KWP 只有 Kerbin 数据；NF 涡旋不进 FAR 气动；
NF 接管使用**当前飞船**的 NF 风（NF 静态 API 是飞船相对量），其他在飞飞船看到同一份风；
NF 只公开 `WindDirWorld`（**环境风**水平方向）与 `WindNow`（含涡旋/湍流的总模长），
接管按题设返回这两者的乘积，不重建涡旋切向/垂直分量；
`WindNow` 含环境风/湍流，所以 > 15 m/s 的普通强风也会触发接管（退出阈值 0.03 / 12 防抖）；
NF 自己的 `windPhysics` 关闭时不接管，避免 FAR 风被清零而 NF 不施力；无游戏内 UI。
接管期间即使没有 NW/KWP，FAR 槽也会被清零（先保存原委托，退出接管时恢复）；
非接管时段仍遵守 0.4.0「无风源不接管」。

## Credits

逻辑：当NaturalWeather、KerbalWeatherProject、FerramAerospaceResearch、Nature's Fury同时安装时，区域的风向会参考KerbalWeatherProject的区域风，并使用NaturalWeather来对载具施力，当没有安装NaturalWeather时，则使用KerbalWeatherProject。
当安装了Nature's Fury，并出现Nature's Fury导致的局部风暴/天气，载具进入影响范围时，则使用Nature's Fury制造的风对载具实施影响

Developed by **ThreeMACH**. Implementation, testing and documentation generated with **DeepSeek V4.1 Flash** (https://github.com/deepseek-ai).

