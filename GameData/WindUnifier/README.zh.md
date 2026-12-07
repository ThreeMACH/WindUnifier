# Wind Unifier 1.4

[English](README.md) · [更新日志](https://github.com/ThreeMACH/WindUnifier/blob/main/CHANGELOG.zh.md)

**让 FAR、NaturalWeather、Kerbal Weather Project、Nature's Fury 的风不再互相打架。**

FAR = Ferram Aerospace Research；NW = NaturalWeather；KWP = Kerbal Weather Project；NF = Nature's Fury。

## 它解决什么问题

同时装几个天气 / 气动 mod 后，风会互相打架：

- FAR 让飞机受一份风，天气面板显示另一份；
- NW 和 KWP 各吹各的；
- NF 的龙卷已经推了飞机，FAR 再按风推一次，力道翻倍；
- 少装一个 mod，有的组合干脆把风清零。

Wind Unifier 在运行时把这些风合成一份，供 FAR、KWP 面板和烟雾 / 粒子共用。
**不修改任何 mod 的文件**，删掉就恢复原样。

## 它怎么工作

**平时，按这个顺序取风：**

1. NW 开着且有风 → 用 NW 的实时风。
2. NW 没装或关了天气 → 用 KWP 的气候风（只有 Kerbin 有数据）。
3. 两个都没有 → 0。

NW 开着但当前没风（着陆、超高、天体不符）时就是 0，不会偷偷用 KWP 补——你在 NW 里关掉的风，不会被加回来。

**NF 不参与这个顺序。** 平时它只影响烟雾等视觉效果；出现龙卷或强风时由 NF 接管：

- FAR 读到的风是 0（NF 自己给飞机施力，避免双算）；
- 烟雾、粒子看到的是 NF 的风。

风暴过去后自动退出，FAR 恢复原来的风。

**不抢别人的风。** 一个可用风源都没有时，Wind Unifier 不碰 FAR 原来的风。

## 常见组合

| 装了 | 飞机受的风 |
|---|---|
| NW + KWP + FAR | NW；NW 关了用 KWP |
| KWP + FAR，无 NW | KWP 气候风 |
| 只有 FAR | FAR 原来的风 |

NF 龙卷 / 强风期间：飞机受 NF 的风。

## 安装

1. 先装 Harmony（HarmonyKSP）。
2. 把 `WindUnifier` 文件夹放进 `KSP/GameData/`。
3. 启动游戏，日志里出现 `[WindUnifier] init` 就说明加载成功。

不需要 ModuleManager；CKAN 搜 `Wind Unifier`。

## 设置

`GameData/WindUnifier/WindUnifier.cfg`，改完重启游戏。一般不用动。

| 键 | 默认 | 作用 |
|---|---|---|
| `enabled` | true | 总开关 |
| `weight` | 0.55 | KWP 气候对 NW 的影响强度 |
| `eveCloudGain` | 0.25 | 穿云风速加成（0 = 关） |
| `maxTotal` | 250 | 总风速上限（m/s，0 = 不限） |
| `nfTakeoverK` | 1 | 龙卷接管开关（0 = 关） |

另外两个（`onlyKerbin`、`debugHud`）见 [TECHNICAL.md](https://github.com/ThreeMACH/WindUnifier/blob/main/TECHNICAL.md)。

## 卸载

删掉 `GameData/WindUnifier/`，重启游戏即可。

## 说明

实现细节、日志排查和公共 API 见 [TECHNICAL.md](https://github.com/ThreeMACH/WindUnifier/blob/main/TECHNICAL.md)（普通玩家不用看）。

由 ThreeMACH 开发；实现、测试与文档由 DeepSeek V4.1 Flash 协助完成。
