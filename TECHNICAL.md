# Wind Unifier 技术说明（1.4）

给要改代码、查补丁、排查兼容的人。玩家向说明见 `README.md` / `README.zh.md`。

## 1. 运行方式

- 纯运行时方案：Harmony 2.x 补丁 + 反射读写，**不改任何第三方 mod 的文件**。
- 必需 Harmony（HarmonyKSP）；缺了插件不加载。
- 无 ModuleManager 配置，无持久化状态。
- 入口：`WindUnifierAddon`（KSPAddon），`WindCore.Init()` 解析目标、打补丁、必要时接管 FAR 风槽。

## 2. 补丁点

| 目标 | 位置 | 作用 |
|---|---|---|
| FAR 风槽 | `FARAtmosphere.SetWindFunction(...)`（参数是风函数委托），槽对象上的 `Function` 属性 | 指向 `WindCore.UnifiedWind`；NF 接管时指向 `ZeroWind` |
| KWP 面板 | `KerbalWxClimo` / `KerbalWxPoint.getWx3D()/getWx2D()` | 风分量 `[0..2]`、湿度 `[5]/[6]` 改写 |
| NW 气候注入 | `NaturalWeather.Overrides.City` + `CityWeight` | 每 30 s 写入一份 `CityWeather`；权重按距离淡出 |

`Resolve()` 逐项 try/catch：某项解析失败只记一次 Warning 并计数，不阻断其他补丁。启动日志的 `patches=6/6` 是成功数/总数。

## 3. 风源与回退链

```
enabled && Active ?
  ├─ NW 就绪（装了且天气开关为 On）
  │    ├─ 当前风非零 → 用 NW
  │    └─ 当前风为零 → 返回 0（不绕过 NW 自己的门控）
  ├─ NW 未就绪（没装 / 关了天气）
  │    ├─ KWP 可用 → 4 参数 climate_api；旧版 KWP → climate_data.getWind
  │    └─ 否则 → 0
  └─ EVE 云增益 → maxTotal 总限幅
```

要点：

- **NW 开着但返回 0 时不用 KWP 补。** NW 的零风可能是它自己的着陆 / 超高 / 天体门控，补 KWP 等于绕过用户开关（1.4 起；0.4.0 不是这样）。
- KWP 只有 Kerbin 数据；`onlyKerbin = true` 时其他天体不查询。
- `climate_api.uwind/vwind/zwind(lat, lon, alt, ut)`：经纬度**度**、高度**米**，返回气象 ENU（u 东 / v 北 / w 天），再用当地东 / 北基向量转到世界系。
- `climate_data` 没有 2 参数风接口；`weather_api.uwind(alt, ut)` 是**最后发射场**的点预报，不能当兜底。
- 结果做 NaN/Inf 守卫：宁返回 0，也不把 NaN 交给 FAR 物理。

## 4. Nature's Fury 接管状态机

- 每 0.5 s 墙钟轮询（不是每帧）；条件：NF 存在、`Fresh`（仍在发布数据）、`PushesCraft`（NF 自己会施力）。
- 进入：`VortexProx > 0.05` 或 `WindNow > 15`。
- 退出：`VortexProx <= 0.03` 且 `WindNow <= 12`（滞回，防止 15 m/s 附近反复切换）。
- 接管期间：
  - FAR 风槽 → `WindCore.ZeroWind`（NF 已 `AddForce`，FAR 再算就是双算）。
  - `UnifiedWind()` → `WindDirWorld.normalized * WindNow`，按 `maxTotal` 限幅。
  - `VisualWind()` 不变（统一风与 NF 风取大）。
- 退出且没有 NW/KWP 可回退：`RestoreSlot()` 恢复接管前捕获的委托，并清空捕获，下次风暴重新捕获。
- `nfTakeoverK = 0` 完全关闭接管（0.4.0 行为）。Wind Unifier 从不写 NF 的设置。

## 5. FAR 风槽的捕获、看护、恢复

- 首次接管前 `CaptureSlot()` 保存槽里原来的委托（若发现已经是 WindCore 自己的就不重复保存）。
- 1 s 看护循环 `CheckSlot()`：期望委托是 `ZeroWind`（接管中）或 `UnifiedWind`（平时）；发现被 KWP/NW 覆盖或已失效就重指。
- `ForceSlot()` 有硬门槛：`!HasWindSource() && !nfTakeover` 时直接返回，**不碰槽**。
  `HasWindSource = (NW 桥接存在 && NW 天气开关 On) || KWP 气候可用`。
- `enabled = false` / `Shutdown()` → `RestoreSlot()`。
- 推论：NW 装了但关了天气、又没 KWP 时，槽保持原样，FAR 用别的 mod 的风；接管期间例外（槽被清零，退出时恢复）。

## 6. 气候注入 NW

- 每 30 s 或飞船移动超 10 km 时，从 KWP 的 `getWind` / `getAmbientWx2D` 组一份 `CityWeather`，写入 `NaturalWeather.Overrides.City`。
- `CityWeight` 前缀补丁返回 `weight * (1 - d / 200 km)`；`d` 是天气列与飞船的大圆距离，≥200 km 归 0；没有活动飞船时退回 `weight`。
- 目的：让 NW 的区域基态跟 KWP 气候走，同时保留 NW 自己的中尺度变化（`weight = 1.0` 会压死它）。

## 7. KWP 面板与湿度跟随

- `getWx3D()[0..2]`：北 / 东 / 天，替换为统一风分量（只有风跟随，温度气压云量仍是 KWP 值）。
- 湿度：`getWx3D()[5]`、`getWx2D()[6]` 取 `max(KWP 值, 云/雨推算值)`：
  云量 > 0.5 → 90–100% 线性；≤ 0.5 → `100 × 云量`；降雨 > 0.1 → 100%。

## 8. EVE 云增益

- 采样 EVE 体积云层的高度带，1 s 缓存；在云内 → `wind × (1 + eveCloudGain)`，方向不变。
- 采样不可用（EVE 纹理 GPU-only、读取必抛异常）或不在云内 → `1 + eveCloudGain × KWP 云量` 线性加成。
- `eveCloudGain = 0` 关闭。

## 9. 配置

| 键 | 默认 | 内部处理 |
|---|---|---|
| `enabled` | true | false 时恢复槽、所有补丁空转 |
| `weight` | 0.55 | 钳 0..1 |
| `eveCloudGain` | 0.25 | ≤0 关闭 |
| `maxTotal` | 250 | ≤0 视为不限 |
| `nfTakeoverK` | 1 | 0 关闭接管，>0 开启（开关式，不做混合） |
| `onlyKerbin` | true | 非 Kerbin 不查 KWP |
| `debugHud` | false | 左上角每秒状态行 |

## 10. 日志

```
[WindUnifier] init: sources nw=True kwp=climate_api far=True nf=True eve=True slot=unified patches=6/6
[WindUnifier] slot original captured: KerbalWeatherProject.KerbalWxClimo.GetTheWind
[WindUnifier] climate injection ok: 12.3m/s 270deg @Kerbin
[WindUnifier] mode=nf-takeover active=True (vortexProx=1.000, windNow=45.2)
[WindUnifier] state: scene=FLIGHT slot=WindCore.ZeroWind city=True status=nf-takeover |v|=45.2m/s ...
[WindUnifier] slot restored: FAR default
```

`sources` 字段：`nw` 桥接是否找到；`kwp=climate_api|getWind|none`；`far` 风槽是否找到；`nf` 天气类型是否找到；`eve` 云管理器是否找到；`slot=unified|original`；`patches` 成功/总数。
`mode=nf-takeover` 只在进入/退出时各打一行；`state` 每 60 s 一行。

## 11. 版本与构建

- 版本号要同步四处：`WindUnifier.csproj`（`Version` / `AssemblyVersion` / `FileVersion` / `InformationalVersion`）、`GameData/WindUnifier/WindUnifier.version`、`WindUnifier.ckan`、README 标题。
- `build.ps1` 构建后把 DLL 复制进源码 `GameData/WindUnifier/Plugins/`，并把根目录 `README.md` / `README.zh.md` 同步到 `GameData/WindUnifier/`（包内副本永远是最新版，不再手工复制）。
- `build.ps1 -Deploy` 额外复制到 `F:\KSP\Kerbal Space Program\GameData\WindUnifier`。

## 12. 已知陷阱

- KWP 是气候平均，不是实时天气；`onlyKerbin` 之外没有数据。
- NF 的静态 API 只给 `WindDirWorld`（环境风水平方向）和 `WindNow`（含涡旋/湍流的总模长）；接管返回两者乘积，不重建涡旋切向/垂直分量。
- `WindNow > 15` 会把普通强风也当成接管条件（这是有意的；靠 12 m/s 退出阈值防抖）。
- 接管用**当前飞船**位置的风；其他在飞飞船会看到同一份风暴风。
- 极地附近东/北基向量的叉积方向单独处理过；纬度换算统一用**度**，不要再乘 `180/π`。
