# Wind Unifier 1.4

**让 KSP 里几个天气 / 气动 mod 别各吹各的风。**

同时装了 FAR、NaturalWeather（NW）、KerbalWeatherProject（KWP）、Nature's Fury（NF）之后，风会互相打架：

- FAR 让飞机受一份风，天气面板显示的是另一份；
- NW 和 KWP 同时装，两套风各说各话；
- NF 的龙卷已经直接推飞机了，FAR 再按风推一次，力道翻倍；
- 有的组合在少装一个 mod 时，干脆把风清零。

Wind Unifier 在运行时把这些风合成一份，给 FAR、KWP 面板和调用 API 的粒子 / 烟雾共用。
**不修改任何 mod 的文件**，删掉就恢复原样。

`KSP 1.12.5` · 需要 Harmony · 可选 NW / KWP / FAR / NF / EVE · MIT

## 装好之后

- **一份风**：NW 装着且开着时，FAR 的受力和 KWP 面板显示的风向风速是同一份；调用 API 的烟雾粒子也看它。NW 关闭时面板保留 KWP 自己的值。
- **缺 mod 也能用**：NW 开着就用 NW；NW 没装或关了天气就用 KWP 气候风；两个都没有就返回 0。
- **不抢别人的风**：一个可用风源都没有时，完全不动 FAR 原来的风。
- **龙卷不双算**：NF 报龙卷或强风时由 NF 独占，FAR 拿到的风是 0，烟雾仍跟着风暴走。
- **穿云风更大**（可选）：云里风速 ×1.25，方向不变。

## 安装

1. 先装 **Harmony**（CKAN 里的 HarmonyKSP）。没有它插件不会加载。
2. 把 `WindUnifier` 文件夹（压缩包里的，或仓库里的 `GameData/WindUnifier`）整个放进 `KSP/GameData/`。
3. 启动游戏，日志里出现下面这行就成功了：

   ```
   [WindUnifier] init: sources nw=True kwp=climate_api far=True nf=True eve=True slot=unified patches=8/8
   ```

4. 不需要 ModuleManager。

CKAN 用户直接搜 `Wind Unifier` 安装。

## 它怎么选风

**NW 装着、天气开着：**

- 当前有风 → 用 NW 的实时风。
- 当前是 0（NW 自己的门控：着陆、超高、天体条件……）→ **就是 0**，不会偷偷用 KWP 补。
  这样你在 NW 里关掉的风，不会被 Wind Unifier 加回来。

**NW 没装，或你在游戏里把 NW 天气关了：**

- 有 KWP → 用 KWP 气候风。
- 没有 → 0。

KWP 只有 **Kerbin** 的数据，其他天体只有 NW 的风（NW 关了就是 0）。

**NF 不在这条链里。** 平时它只影响视觉（有风暴时烟雾跟 NF）；只有出现龙卷或强风时，才由它接管，见下一节。

## 龙卷接管（1.4 新增）

在飞行中，Wind Unifier 每 0.5 秒查一次 NF 的状态；NF 还在更新数据、并且会施力时，满足下面任一条件就接管：

- 涡旋靠近：`VortexProx > 0.05`，或
- 风速很大：`WindNow > 15 m/s`

接管期间：

- **FAR 拿到的风是 0** —— NF 已经自己给飞机施力，FAR 不能再算一遍。
- **API 返回 NF 的风** —— 烟雾、粒子、其他 mod 看到的是风暴的风，风速按 `maxTotal` 限幅。
- 风暴过去后自动退出（涡旋 ≤ 0.03 且风速 ≤ 12 m/s），FAR 恢复原来的风。

不想要这个行为：cfg 里把 `nfTakeoverK` 设为 `0`，恢复 0.4.0 的旧行为。
NF 自己把 `windPhysics` 关掉时不会接管；Wind Unifier 也不会改 NF 的任何设置。

## 常见组合下的表现

| 你装了什么 | 飞机受的风 | 说明 |
|---|---|---|
| NW + KWP + FAR | NW；NW 关了才用 KWP | 全功能 |
| NW + FAR | NW | KWP 相关的面板 / 湿度改动跳过 |
| KWP + FAR，无 NW | KWP 气候风（仅 Kerbin） | 没装 NW 时的主用法 |
| 只有 FAR | FAR 原来的风 | 完全不接管 |
| NW 装了但关了天气，无 KWP | FAR 原来的风（没有就 0） | 启动时：统一 API 返回 0，不去动 FAR 槽 |
| 只有 NF，普通天气 | FAR 原来的风 | NF 只管自己的力 |
| 只有 NF，龙卷 / 强风 | NF 的风 | FAR 拿到 0，不双算 |
| `enabled = false` | 恢复原样 | 插件不介入 |

## 配置

文件：`GameData/WindUnifier/WindUnifier.cfg`。改完要重启游戏 —— 没有游戏内界面。

| 键 | 默认 | 白话解释 | 什么时候改 |
|---|---|---|---|
| `enabled` | `true` | 总开关 | 想临时让 Wind Unifier 完全不插手 |
| `weight` | `0.55` | KWP 气候风对 NW 的影响有多强 | 觉得 NW 的天气变化被压平了就调小；`1.0` 会压死 NW 自己的变化 |
| `eveCloudGain` | `0.25` | 穿云时风速加成 | `0` = 关闭；觉得穿云风不够大就加 |
| `maxTotal` | `250` | 总风速上限（m/s） | `0` = 不限；怕极端天气把飞机吹飞就调低 |
| `nfTakeoverK` | `1` | 龙卷接管开关 | `0` = 关闭（旧行为） |
| `onlyKerbin` | `true` | 只在 Kerbin 用 KWP 数据 | 一般不用动 |
| `debugHud` | `false` | 左上角每秒显示当前风 | 排查问题时打开 |

## 出问题了看哪里

看 `KSP.log` 里 `[WindUnifier]` 开头的行：

- 启动时一行 `init: sources ...` —— 认到了哪些 mod。
- 飞行中每 60 秒一行 `state: ...` —— 当前用哪份风。
- 龙卷接管进入 / 退出各一行（不刷屏）：

  ```
  [WindUnifier] mode=nf-takeover active=True (vortexProx=1.000, windNow=45.2)
  ```

**风一直是 0？** 先看 `init` 那行：

- `nw=False kwp=none`：两个风源都没认到，检查 mod 是否装对。
- `nw=True` 但风为 0：NW 开着，它自己判定当前不该有风（着陆、超高、天体条件）。想改用 KWP，只能在 NW 里关掉天气。

**龙卷时 FAR 读数是 0？** 正常，见上面「龙卷接管」。

**KWP 面板的温度 / 气压不变？** 只有风跟随统一风，温度、气压、云量仍是 KWP 自己的值。

## 已知限制

- KWP 是**气候平均**（按月 / 季节），不是实时天气，只给区域趋势；日常变化由 NW 提供。
- KWP 只有 Kerbin 数据，其他天体没有气候风。
- KWP 面板 / 湿度只在 NW 就绪（装着且开着）时跟随；NW 关闭时面板保留 KWP 自己的值。
- NF 的龙卷不进 FAR 气动，飞机是被 NF 的直接力推的。
- 接管用的是**当前飞船**位置的 NF 风，其他在飞的飞船会看到同一份风暴风。
- 飞行中途把 NW 天气关掉、又没有 KWP 时，FAR 槽不会自动退回，FAR 会读到 0，直到别的 mod 重新设置风槽或有风源回来；启动时就关掉 NW 不受影响。
- 没有游戏内界面，只能改 cfg 重启。

## 卸载 / 回滚

删除 `GameData/WindUnifier/` 即可，其他文件一概不动。
重启后 FAR 会用回原来的风；插件不写任何持久化状态。
回滚旧版：删掉文件夹，换回旧版的 `GameData/WindUnifier/`。

## 给其他 mod 作者

```csharp
using WindUnifier;

bool active = API.IsActive;
string status = API.Status;
Vector3 aero   = API.UnifiedWind(body, part, position);  // 气动风：NW → KWP；龙卷时是 NF 的风
Vector3 visual = API.VisualWind(body, part, position);   // 视觉风：取统一风与 NF 风中较大的
```

**别把 `VisualWind()` 喂给 FAR 或任何气动力** —— NF 已经自己施力，再用一次就是双算。
想知道当前是不是接管状态，看 `API.Status` 是否以 `nf-takeover` 开头。

## 技术细节

补丁点、回退链、FAR 风槽的接管与恢复、边界条件，见 [`TECHNICAL.md`](TECHNICAL.md)。

## 致谢

ThreeMACH 开发；实现、测试与文档由 DeepSeek V4.1 Flash 协助。
